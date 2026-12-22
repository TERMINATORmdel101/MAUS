# Contrôle des quatre fiches de winget d'une version : numéro, adresse de l'installateur, empreinte, date, code produit, pages liées.
# Le script LIT et COMPARE : il ne copie, ne change et n'envoie rien (ni vers le fork, ni vers microsoft/winget-pkgs). Les fiches se
# préparent à la main (CLAUDE.md, « Publier une version », étape 5) ; ce script dit seulement ce qui ne colle pas. « winget validate --manifest »
# reste à lancer à part : il contrôle la forme, ce script contrôle les valeurs.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\fiches-winget.ps1 -Fiches C:\winget-pkgs\manifests\t\TERMINATORmdel101\MAUS\0.8.9
#
# Options : -Fiches (dossier des quatre fiches de la version, obligatoire) ; -Version X.Y.Z (sinon Directory.Build.props) ;
# -Dossier (fichiers de la version, déjà téléchargés : le .sha256 de l'installateur y est lu ; sinon il est lu sur la page publique) ;
# -Date aaaa-mm-jj (date de sortie attendue ; sinon la date de la page publique, ou celle d'aujourd'hui avec -Dossier) ;
# -Precedente (dossier des fiches de la version d'avant : les lignes qui changent en dehors des cinq habituelles sont listées « à relire »).
#
# Chaque contrôle finit par OK, ÉCHEC ou INDÉTERMINÉ (lecture impossible). Un INDÉTERMINÉ n'est jamais compté comme une réussite.
# Code de sortie : 0 = tout est OK ; 1 = au moins un ÉCHEC ; 2 = aucun échec, mais au moins un INDÉTERMINÉ.
# Même famille : tools\verifier-publication.ps1. Enregistré en UTF-8 avec BOM : sans lui, PowerShell 5.1 lit mal les accents.

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Fiches,
    [string]$Version,
    [string]$Dossier,
    [string]$Date,
    [string]$Precedente
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$repo = 'TERMINATORmdel101/MAUS'
$identifier = 'TERMINATORmdel101.MAUS'
$script:ok = 0
$script:failed = @()
$script:unknown = @()

function Add-Result([string]$State, [string]$Text) {
    switch ($State) {
        'OK' { $script:ok++; "  OK          $Text" }
        'ECHEC' { $script:failed += $Text; "  ÉCHEC       $Text" }
        default { $script:unknown += $Text; "  INDÉTERMINÉ $Text" }
    }
}

# Toutes les valeurs d'une clé dans une fiche (une clé peut revenir : InstallerSha256 par architecture), sans guillemets autour.
function Get-Values([string]$Text, [string]$Key) {
    @([regex]::Matches($Text, "(?m)^[ \t]*(?:-[ \t]+)?${Key}:[ \t]*(.*?)[ \t]*\r?$") | ForEach-Object { $_.Groups[1].Value.Trim().Trim("'", '"') })
}

# Une clé qui doit avoir exactement cette valeur, partout où elle est écrite dans la fiche.
function Test-Key([string]$File, [string]$Text, [string]$Key, [string]$Wanted) {
    $values = @(Get-Values $Text $Key)
    if ($values.Count -eq 0) { Add-Result 'ECHEC' "$File : $Key manque" }
    else {
        $wrong = @($values | Where-Object { $_ -ne $Wanted })
        if ($wrong.Count -eq 0) { Add-Result 'OK' "$File : $Key = $Wanted" }
        else { Add-Result 'ECHEC' "$File : $Key vaut $($wrong -join ', ') au lieu de $Wanted" }
    }
}

if (-not $Version) {
    $props = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'Directory.Build.props')
    if ($props -match '<Version>([^<]+)</Version>') { $Version = $Matches[1].Trim() }
    else { throw 'Version introuvable dans Directory.Build.props : donner -Version.' }
}
if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw "Numéro de version inattendu : $Version" }
$installerName = "MAUS-$Version-installation.exe"
"Contrôle des fiches winget de la version $Version : $Fiches"
''

# 1. Les quatre fiches, et rien d'autre.
$names = @("$identifier.yaml", "$identifier.installer.yaml", "$identifier.locale.en-US.yaml", "$identifier.locale.fr-FR.yaml")
$text = @{}
foreach ($name in $names) {
    $path = Join-Path $Fiches $name
    if (Test-Path -LiteralPath $path) { $text[$name] = Get-Content -Raw -Encoding UTF8 -LiteralPath $path; Add-Result 'OK' "fiche présente : $name" }
    else { Add-Result 'ECHEC' "fiche absente : $name" }
}
if (Test-Path -LiteralPath $Fiches) {
    $others = @(Get-ChildItem -LiteralPath $Fiches -File | Where-Object { $names -notcontains $_.Name } | ForEach-Object { $_.Name })
    if ($others.Count -gt 0) { Add-Result 'ECHEC' "fichier en trop dans le dossier des fiches : $($others -join ', ')" }
}

# 2. Identifiant, numéro et version du schéma, dans chaque fiche.
$schemas = @()
foreach ($name in $text.Keys) {
    Test-Key $name $text[$name] 'PackageIdentifier' $identifier
    Test-Key $name $text[$name] 'PackageVersion' $Version
    $schemas += @(Get-Values $text[$name] 'ManifestVersion')
}
if (@($schemas | Sort-Object -Unique).Count -gt 1) { Add-Result 'ECHEC' "les fiches n'ont pas toutes la même ManifestVersion : $((@($schemas | Sort-Object -Unique)) -join ', ')" }

# 3. L'installateur : adresse, empreinte, code produit, date.
$installerFile = "$identifier.installer.yaml"
if ($text.ContainsKey($installerFile)) {
    $yaml = $text[$installerFile]
    Test-Key $installerFile $yaml 'InstallerUrl' "https://github.com/$repo/releases/download/$Version/$installerName"

    $hash = $null
    try {
        if ($Dossier) {
            $hashFile = Join-Path $Dossier "$installerName.sha256"
            if (Test-Path -LiteralPath $hashFile) { $hash = Get-Content -Encoding UTF8 -LiteralPath $hashFile | Where-Object { $_.Trim() } | Select-Object -First 1 }
        }
        else {
            $hash = (Invoke-WebRequest -Uri "https://github.com/$repo/releases/download/$Version/$installerName.sha256" -UseBasicParsing -TimeoutSec 60).Content
            if ($hash -is [byte[]]) { $hash = [Text.Encoding]::UTF8.GetString($hash) }
            $hash = ($hash -split "`n" | Where-Object { $_.Trim() } | Select-Object -First 1)
        }
    }
    catch { $hash = $null }
    if ($hash -and $hash -match '^([0-9A-Fa-f]{64})\s+(\S+)\s*$' -and $Matches[2] -eq $installerName) { Test-Key $installerFile $yaml 'InstallerSha256' $Matches[1].ToUpperInvariant() }
    else { Add-Result 'INDETERMINE' "l'empreinte publiée de $installerName n'a pas pu être lue (donner -Dossier avec le fichier .sha256)" }

    # Le code produit vient de l'installateur lui-même (AppId d'Inno Setup, suivi de « _is1 »).
    $iss = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'installer\MAUS.iss')
    if ($iss -match '(?m)^AppId=\{\{([0-9A-Fa-f-]{36})\}?\s*$') {
        Test-Key $installerFile $yaml 'ProductCode' ("{" + $Matches[1].ToUpperInvariant() + "}_is1")
    }
    else { Add-Result 'INDETERMINE' 'l''AppId de installer\MAUS.iss n''a pas pu être lu' }
    if ($iss -match '(?m)^MinVersion=(\d+\.\d+\.\d+)\s*$') {
        $min = @(Get-Values $yaml 'MinimumOSVersion')
        if ($min.Count -eq 1 -and ($min[0] -eq $Matches[1] -or $min[0] -eq "$($Matches[1]).0")) { Add-Result 'OK' "$installerFile : MinimumOSVersion = $($min[0]) (celle de l'installateur)" }
        else { Add-Result 'ECHEC' "$installerFile : MinimumOSVersion vaut $($min -join ', '), l'installateur demande $($Matches[1])" }
    }
    else { Add-Result 'INDETERMINE' 'la version minimale de Windows (MinVersion) de installer\MAUS.iss n''a pas pu être lue' }

    # La date de sortie : celle de la page publique, ou celle donnée, ou celle d'aujourd'hui avec -Dossier.
    $dates = @()
    if ($Date) { $dates = @($Date) }
    elseif ($Dossier) { $dates = @((Get-Date).ToString('yyyy-MM-dd'), (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')) }
    else {
        try {
            $page = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/$Version" -Headers @{ 'User-Agent' = 'fiches-winget' } -TimeoutSec 60
            $published = [datetime]::Parse([string]$page.published_at, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AdjustToUniversal)
            $dates = @($published.ToString('yyyy-MM-dd'), $published.ToLocalTime().ToString('yyyy-MM-dd'))
        }
        catch { $dates = @() }
    }
    if ($dates.Count -eq 0) { Add-Result 'INDETERMINE' 'la date de sortie attendue n''a pas pu être lue (donner -Date aaaa-mm-jj)' }
    else {
        $found = @(Get-Values $yaml 'ReleaseDate')
        if ($found.Count -ne 1) { Add-Result 'ECHEC' "$installerFile : ReleaseDate manque ou est écrite plusieurs fois" }
        elseif ($dates -contains $found[0]) { Add-Result 'OK' "$installerFile : ReleaseDate = $($found[0])" }
        else { Add-Result 'ECHEC' "$installerFile : ReleaseDate vaut $($found[0]), la sortie est du $($dates[0])" }
    }
}

# 4. Les pages liées : notes de la version, site d'aide.
$links = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'src\Maus.Core\ProjectLinks.cs')
$help = $null
if ($links -match 'HelpSite \{ get; \} = new\("([^"]+)"\)') { $help = $Matches[1] }
foreach ($name in @("$identifier.locale.en-US.yaml", "$identifier.locale.fr-FR.yaml")) {
    if ($text.ContainsKey($name)) { Test-Key $name $text[$name] 'ReleaseNotesUrl' "https://github.com/$repo/releases/tag/$Version" }
}
$english = "$identifier.locale.en-US.yaml"
if ($text.ContainsKey($english)) {
    if ($help) { Test-Key $english $text[$english] 'PublisherSupportUrl' $help }
    else { Add-Result 'INDETERMINE' 'l''adresse du site d''aide de ProjectLinks.cs n''a pas pu être lue' }
}

# 5. Ce qui change par rapport à la version d'avant, en dehors des cinq lignes qui changent à chaque version.
if ($Precedente) {
    $usual = 'PackageVersion|InstallerUrl|InstallerSha256|ReleaseDate|ReleaseNotesUrl'
    $review = @()
    $compared = 0
    foreach ($name in $names) {
        $before = Join-Path $Precedente $name
        if (-not (Test-Path -LiteralPath $before)) { Add-Result 'INDETERMINE' "la fiche d'avant n'a pas pu être lue, rien n'est comparé pour $name (dossier : $Precedente)"; continue }
        if (-not $text.ContainsKey($name)) { Add-Result 'INDETERMINE' "la fiche $name de cette version manque, rien n'est comparé"; continue }
        $compared++
        $old = @((Get-Content -Encoding UTF8 -LiteralPath $before) | ForEach-Object { $_.TrimEnd() })
        $new = @(($text[$name] -split "\r?\n") | ForEach-Object { $_.TrimEnd() })
        $diff = Compare-Object $old $new | Where-Object { $_.InputObject.Trim() -and $_.InputObject -notmatch "^[ \t]*(-[ \t]+)?($usual):" }
        foreach ($d in $diff) { $review += "$name : $(if ($d.SideIndicator -eq '=>') { 'nouveau' } else { 'ancien' }) : $($d.InputObject.Trim())" }
    }
    if ($review.Count -eq 0) {
        # « Rien n'a changé » ne se dit que si les quatre fiches ont été comparées.
        if ($compared -eq $names.Count) { Add-Result 'OK' 'rien d''autre n''a changé depuis la version d''avant que les cinq lignes habituelles' }
    }
    else { '  À relire    ce qui a changé en plus des cinq lignes habituelles :'; $review | ForEach-Object { "              $_" } }
}
else { '  À savoir    aucune comparaison avec la version d''avant (option -Precedente)' }

''
if ($script:failed.Count -gt 0) {
    "ÉCHEC : $($script:failed.Count) contrôle(s) en échec, $($script:unknown.Count) indéterminé(s), $($script:ok) réussi(s)."
    exit 1
}
if ($script:unknown.Count -gt 0) {
    "NON CONCLUANT : aucun échec, mais $($script:unknown.Count) contrôle(s) indéterminé(s) ($($script:ok) réussi(s)). Ne pas envoyer les fiches sans les avoir faits à la main."
    exit 2
}
"TOUT EST OK : $($script:ok) contrôle(s) réussi(s). Reste « winget validate --manifest » à lancer."
exit 0
