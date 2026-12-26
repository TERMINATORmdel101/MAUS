# Essai de réparation : ouvre le vrai MAUS sur une machine neuve de GitHub, clique comme une personne (« Tester mon PC », « Réparer »,
# « Optimiser », « Annuler »), et relit chaque réglage dans Windows après chaque étape, sans passer par MAUS.
# Lancé par le travail « reparation » de build-installer.yml. Une image de chaque écran reste sept jours sur la page du passage.
#
#   ./tools/essai-reparation.ps1 -Nouvelle <dossier de l'installateur> -Images <dossier> [-Ancienne <dossier de l'installateur>] [-Mode <mode>]
#
# Avec -Ancienne : les corrections sont faites par l'ancienne version, puis annulées par la nouvelle, installée par-dessus.
# -Mode avec-droits : MAUS s'ouvre avec les droits administrateur du compte de la machine (celui-là n'en a jamais d'autres).
# -Mode comme-un-pc : le compte de la session, avec les droits retenus par Windows comme sur un PC de particulier ; MAUS s'ouvre sans
#                     droits et lance lui-même son moteur administrateur séparé.
# -Mode sans-droits : pareil, mais avec un second compte. La session reste celle du premier : MAUS doit laisser les réglages de profil de
#                     côté, et ne corriger que ceux du PC.
# -Mode refus       : un compte standard ouvre MAUS, et Windows refuse les droits. MAUS doit le dire et ne rien changer.
# -Mode disque-formate : comme-un-pc, sur un disque de Windows dont la racine a gardé les droits que pose un formatage. La 0.9.0 y refusait
#                     toutes les corrections. Rien n'est formaté : ces droits sont posés avant MAUS, et ceux d'origine reviennent à la fin.
# -Mode accidents   : comme-un-pc, quand ça se passe mal (essais 9, 10 et 11 de docs/criteres-beta.md). « Non » au point de restauration ; la
#                     croix pendant les corrections ; MAUS et son moteur arrêtés d'un coup entre deux écritures. Le PC, lui, n'est pas éteint.
# -Mode verdicts    : avec-droits, sans rien corriger (essais 7 et 12). Un pare-feu allumé, puis coupé, par un réglage imposé à Windows ; un
#                     journal de Windows vidé. MAUS doit dire ce que Windows applique vraiment.
#
# Une panne ordinaire est posée avant : le service Windows Update désactivé. C'est ce que « Réparer » doit remettre en état.
# Les réglages d'origine sont photographiés sans MAUS juste avant la première correction : son journal doit dire la même chose, et la même
# photo doit revenir à la fin. Une correction cochée et pas faite, faite sans être cochée, refusée ou sans effet fait échouer l'essai.
#
# Ce que cela ne prouve pas : ces machines donnent les droits administrateur sans montrer la demande de Windows. Personne ne répond donc
# « Oui » ou « Non » à cette demande-là. Rien n'est redémarré. Et les machines « Windows 11 » ont un processeur ARM : MAUS, fait pour les
# processeurs x64, y tourne par émulation. Un PC Windows 11 ordinaire n'est pas essayé ici.
#
# À tenir à jour : un texte de l'écran qui change (RepairTrialTests le dit) ; une correction ailleurs dans le registre (l'essai répond « la
# photo de départ ne le couvrait pas » : ajouter la zone à $zones) ; la dernière version publiée, avec son empreinte, dans build-installer.yml.
param([string]$Nouvelle, [string]$Ancienne, [string]$Images, [ValidateSet('avec-droits', 'comme-un-pc', 'sans-droits', 'refus', 'disque-formate', 'accidents', 'verdicts')][string]$Mode = 'avec-droits')

$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Cet essai change des réglages de Windows : il ne tourne que sur une machine jetable de GitHub.' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Essai -Name Ecran -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Animation { public uint Size; public int MinAnimate; }
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
public static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint notify);
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
public static extern bool SystemParametersInfo(uint action, uint param, ref Animation value, uint notify);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Cadre { public int Gauche; public int Haut; public int Droite; public int Bas; }
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool GetWindowRect(System.IntPtr window, ref Cadre frame);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PrintWindow(System.IntPtr window, System.IntPtr picture, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool SetCursorPos(int x, int y);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern void mouse_event(uint flags, uint x, uint y, uint data, System.UIntPtr extra);
[System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
public static extern bool OpenProcessToken(System.IntPtr process, uint access, ref System.IntPtr token);
[System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
public static extern bool GetTokenInformation(System.IntPtr token, int kind, ref int value, int size, ref int needed);
[System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern bool SetFileSecurityW(string name, uint information, byte[] descriptor);
[System.Runtime.InteropServices.DllImport("ntdll.dll")]
public static extern int NtSuspendProcess(System.IntPtr process);
[System.Runtime.InteropServices.DllImport("ntdll.dll")]
public static extern int NtResumeProcess(System.IntPtr process);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public struct Depart { public int Size; public string Reserved; public string Desktop; public string Title; public int X; public int Y; public int Width; public int Height; public int Columns; public int Rows; public int Fill; public int Flags; public short Show; public short More; public System.IntPtr Extra; public System.IntPtr In; public System.IntPtr Out; public System.IntPtr Error; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Lance { public System.IntPtr Process; public System.IntPtr Thread; public int ProcessId; public int ThreadId; }
[System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern bool CreateProcessWithLogonW(string user, string domain, string password, int logon, string program, System.Text.StringBuilder line, int flags, System.IntPtr environment, string folder, ref Depart start, ref Lance launched);
'@

$installed = Join-Path $env:ProgramFiles 'MAUS'
$journal = Join-Path $env:ProgramData 'MAUS\journal'
$ecarts = [Collections.Generic.List[string]]::new()
$script:maus = $null
$script:notes = [Collections.Generic.List[string]]::new()
$script:personne = $null
$script:identite = $null
$script:photo = $null
$script:non = @()
$script:numero = 0
$null = New-Item -ItemType Directory -Force $Images

$element = [System.Windows.Automation.AutomationElement]
$descendants = [System.Windows.Automation.TreeScope]::Descendants
$children = [System.Windows.Automation.TreeScope]::Children
$kinds = [System.Windows.Automation.ControlType]

function Add-Ecart([string]$Text) { $ecarts.Add($Text); Write-Host "ÉCART : $Text" }

# ---- La personne qui ouvre MAUS ----

# Un programme lancé par ce compte, dans la session affichée, avec son profil. Windows retire alors les droits d'un administrateur
# ordinaire, comme à l'ouverture de sa session.
function Start-AsPerson([string]$Program, [string]$Arguments, [switch]$Hidden) {
    $start = [Essai.Ecran+Depart]::new()
    $start.Size = [Runtime.InteropServices.Marshal]::SizeOf([type][Essai.Ecran+Depart])
    if ($Hidden) { $start.Flags = 1; $start.Show = 0 }
    $launched = [Essai.Ecran+Lance]::new()
    $line = [Text.StringBuilder]::new("`"$Program`" $Arguments")
    $done = [Essai.Ecran]::CreateProcessWithLogonW($script:identite.Name, $env:COMPUTERNAME, $script:identite.Password, 1, $Program, $line, 0, [IntPtr]::Zero, (Split-Path $Program), [ref]$start, [ref]$launched)
    if (-not $done) { throw "Windows n'a pas lancé $Program pour ce compte (code $([Runtime.InteropServices.Marshal]::GetLastWin32Error()))" }
    Get-Process -Id $launched.ProcessId
}

# Un compte jetable, sur une machine jetable : mot de passe tiré au hasard, jamais affiché.
function New-Person([switch]$Administrator) {
    $script:personne = @{ Name = 'essai'; Password = 'Aa1!' + [guid]::NewGuid().ToString('N').Substring(0, 10) }
    $null = net.exe user $script:personne.Name $script:personne.Password /add
    if ($LASTEXITCODE -ne 0) { throw "compte d'essai impossible (code $LASTEXITCODE)" }
    if ($Administrator) {
        $group = ([Security.Principal.SecurityIdentifier]'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
        $null = net.exe localgroup $group $script:personne.Name /add
        if ($LASTEXITCODE -ne 0) { throw "compte d'essai : groupe $group refusé (code $LASTEXITCODE)" }
    }
    $script:identite = $script:personne
    $script:personne.Sid = ([Security.Principal.NTAccount]"$env:COMPUTERNAME\$($script:personne.Name)").Translate([Security.Principal.SecurityIdentifier]).Value
    # Un programme qui ne fait rien : il garde ouverts les réglages de ce compte, pour les relire même quand MAUS est fermé.
    $script:personne.Garde = Start-AsPerson "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '-NoProfile -Command Start-Sleep -Seconds 3000' -Hidden
    Start-Sleep -Seconds 5
    $script:personne.Dossier = (Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$($script:personne.Sid)").ProfileImagePath
    Write-Host "Compte d'essai : $(if ($Administrator) { 'administrateur ordinaire' } else { 'standard' }), profil $($script:personne.Dossier)"
}

# Le compte de la session, rouvert comme le ferait une personne : Windows lui retient alors ses droits d'administrateur. Il faut pour cela un
# mot de passe connu, tiré au hasard et jamais affiché : la machine est jetée à la fin du passage.
function Set-SameAccount {
    Set-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name FilterAdministratorToken -Value 1 -Type DWord
    $script:identite = @{ Name = $env:USERNAME; Password = 'Aa1!' + [guid]::NewGuid().ToString('N').Substring(0, 10) }
    $null = net.exe user $script:identite.Name $script:identite.Password
    if ($LASTEXITCODE -ne 0) { throw "mot de passe d'essai refusé (code $LASTEXITCODE)" }
    Write-Host "Compte d'essai : celui de la session, droits retenus par Windows"
}

function Get-LocalFolder { if ($script:personne) { Join-Path $script:personne.Dossier 'AppData\Local' } else { $env:LOCALAPPDATA } }

# ---- La racine du disque de Windows ----

# Ce qu'un formatage pose à la racine d'un disque, et que certains PC ont gardé sur celui de Windows : « Modification » (0x1301bf) pour les
# utilisateurs authentifiés (AU), en plus de SYSTEM (SY), des administrateurs (BA) et de la lecture pour les utilisateurs (BU).
$formattedRights = 'D:(A;OICIIO;GA;;;BA)(A;;FA;;;BA)(A;OICIIO;GA;;;SY)(A;;FA;;;SY)(A;OICIIO;SDGXGWGR;;;AU)(A;;0x1301bf;;;AU)(A;;0x1200a9;;;BU)(A;OICIIO;GXGR;;;BU)'

function Get-RootRights { (Get-Acl -LiteralPath "$env:SystemDrive\").Sddl }

# Chaque droit de ce texte, dans un ordre fixe : quand il les relit, Windows les range et les étiquette à sa façon.
function Get-RightList([string]$Sddl) { ([regex]::Matches($Sddl, '\([^)]+\)').Value | Sort-Object) -join '' }

# La racine seulement : ce que le disque contient garde ses droits, et son propriétaire ne change pas.
function Set-RootRights([string]$Sddl) {
    $descriptor = [Security.AccessControl.RawSecurityDescriptor]::new($Sddl)
    $bytes = [byte[]]::new($descriptor.BinaryLength)
    $descriptor.GetBinaryForm($bytes, 0)
    if (-not [Essai.Ecran]::SetFileSecurityW("$env:SystemDrive\", 4, $bytes)) { throw "droits de $env:SystemDrive\ refusés par Windows (code $([Runtime.InteropServices.Marshal]::GetLastWin32Error()))" }
    $now = Get-RootRights
    Write-Host "Droits de $env:SystemDrive\ : $now"
    if ((Get-RightList $now) -ne (Get-RightList $Sddl)) { throw "droits de $env:SystemDrive\ : il fallait « $Sddl »" }
}

# ---- Regarder et cliquer ----

function Get-OfKind($Root, $Kind, $Scope = $descendants) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($element::ControlTypeProperty, $Kind)
    try { @($Root.FindAll($Scope, $condition)) } catch [System.Windows.Automation.ElementNotAvailableException] { @() }
}

# Les fenêtres de MAUS : celles du bureau, et celles qu'elles possèdent (les questions). Le moteur administrateur est un second MAUS.exe.
function Get-MausWindow {
    foreach ($process in @(Get-Process MAUS -ErrorAction SilentlyContinue)) {
        $mine = [System.Windows.Automation.PropertyCondition]::new($element::ProcessIdProperty, $process.Id)
        foreach ($window in @($element::RootElement.FindAll($children, $mine))) {
            $window
            Get-OfKind $window $kinds::Window
        }
    }
}

# Ce programme a-t-il les droits administrateur ? Lu dans Windows, pas demandé à MAUS.
function Test-Elevated($Process) {
    $token = [IntPtr]::Zero; $value = 0; $needed = 0
    try { if (-not [Essai.Ecran]::OpenProcessToken($Process.Handle, 8, [ref]$token)) { return 'illisible' } } catch { return 'illisible' }
    if (-not [Essai.Ecran]::GetTokenInformation($token, 20, [ref]$value, 4, [ref]$needed)) { return 'illisible' }
    if ($value -ne 0) { 'oui' } else { 'non' }
}

# Le moteur administrateur séparé : un second MAUS.exe, qui n'existe que si la fenêtre n'a pas les droits elle-même.
function Show-Engine([int]$Expected) {
    $engines = @(Get-Process MAUS -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $script:maus.Id })
    foreach ($engine in $engines) { Write-Host "moteur administrateur séparé : processus $($engine.Id), droits administrateur : $(Test-Elevated $engine)" }
    if ($engines.Count -ne $Expected) { Add-Ecart "moteur administrateur séparé : $Expected attendu(s), $($engines.Count) trouvé(s)" }
}
$separate = [int]($Mode -in 'comme-un-pc', 'sans-droits', 'disque-formate', 'accidents')

# Espaces insécables et apostrophes courbes ramenés à la forme simple : les textes cherchés s'écrivent alors comme au clavier.
function Get-Name($Item) { try { ([string]$Item.Current.Name) -replace '[\u00A0\u202F]', ' ' -replace '\u2019', "'" } catch { '' } }

function Find-Item($Kind, [string]$Pattern) {
    foreach ($window in Get-MausWindow) {
        foreach ($item in Get-OfKind $window $Kind) { if ((Get-Name $item) -match $Pattern) { return $item } }
    }
}

# Le premier bouton de ce nom qui répond : un bouton grisé (séance déjà annulée) n'arrête pas la recherche.
function Find-Button([string]$Pattern) {
    foreach ($window in Get-MausWindow) {
        foreach ($item in Get-OfKind $window $kinds::Button) { if ((Get-Name $item) -match $Pattern -and $item.Current.IsEnabled) { return $item } }
    }
}

function Find-ById([string]$Id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($element::AutomationIdProperty, $Id)
    foreach ($window in Get-MausWindow) {
        try { if ($item = $window.FindFirst($descendants, $condition)) { return $item } } catch [System.Windows.Automation.ElementNotAvailableException] { }
    }
}

# L'écran du constat est affiché (son titre n'a un nom que depuis la 0.8.9 ; ce bouton y est depuis la 0.8.8).
function Find-Result { if ($title = Find-ById 'VerdictHeading') { $title } else { Find-Button '^Voir tout le détail$' } }

function Push-Button($Button) {
    Write-Host "clic : « $(Get-Name $Button) »"
    $Button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# Une image de chaque fenêtre de MAUS (même cachée par une autre), et tout ce que MAUS y a écrit, dans le journal du passage.
function Save-Window($Window, [string]$Path) {
    $handle = [IntPtr]$Window.Current.NativeWindowHandle
    $frame = [Essai.Ecran+Cadre]::new()
    if ($handle -eq [IntPtr]::Zero -or -not [Essai.Ecran]::GetWindowRect($handle, [ref]$frame)) { return }
    $bitmap = [System.Drawing.Bitmap]::new([math]::Max(1, $frame.Droite - $frame.Gauche), [math]::Max(1, $frame.Bas - $frame.Haut))
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $picture = $graphics.GetHdc()
    $null = [Essai.Ecran]::PrintWindow($handle, $picture, 2)
    $graphics.ReleaseHdc($picture)
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}

function Save-Screen([string]$Name) {
    $script:numero++
    $title = '{0:00}-{1}' -f $script:numero, $Name
    $rank = 0
    foreach ($window in @(Get-MausWindow)) {
        try { Save-Window $window (Join-Path $Images "$title$(if ($rank) { "-$rank" }).png"); $rank++ } catch { Write-Host "image impossible : $($_.Exception.Message)" }
    }
    Write-Host "::group::Écran $title"
    if (-not $script:maus.HasExited) {
        $seen = [Collections.Generic.HashSet[string]]::new()
        foreach ($window in Get-MausWindow) {
            Write-Host "[fenêtre] $(Get-Name $window)"
            foreach ($item in @($window.FindAll($descendants, [System.Windows.Automation.Condition]::TrueCondition)) | Select-Object -First 900) {
                try {
                    $kind = $item.Current.ControlType
                    if ($kind -notin $kinds::Text, $kinds::Button, $kinds::CheckBox, $kinds::Edit) { continue }
                    $text = (Get-Name $item) -replace '[\uE000-\uF8FF]', '' -replace '\s+', ' '
                    if ($kind -eq $kinds::Edit) { $text += ' = ' + $item.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
                    if ($text.Trim().Length -gt 1 -and $seen.Add("$($kind.ProgrammaticName)$text")) { Write-Host ('  {0,-9} {1}' -f ($kind.ProgrammaticName -replace 'ControlType\.', ''), $text.Trim()) }
                }
                catch [System.Windows.Automation.ElementNotAvailableException] { }
                catch [System.InvalidOperationException] { }
            }
        }
    }
    Write-Host '::endgroup::'
}

# Questions auxquelles l'essai répond « Oui », ou « Non » si $script:non cite leur titre. Toute autre question l'arrête : personne ne l'a prévue.
$expectedQuestions = '^(Appliquer les corrections \?|Protection du système coupée|Point de restauration impossible|Annuler \?|MAUS \(administrateur\) : annulation sensible)$'

function Set-Front($Window) {
    $frame = [Essai.Ecran+Cadre]::new()
    if (-not [Essai.Ecran]::GetWindowRect([IntPtr]$Window.Current.NativeWindowHandle, [ref]$frame)) { return }
    $null = [Essai.Ecran]::SetCursorPos($frame.Gauche + 120, $frame.Haut + 14)
    [Essai.Ecran]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    [Essai.Ecran]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}

# Une question de MAUS est ouverte : elle seule a un bouton « Oui ».
function Find-Question { Get-MausWindow | Where-Object { Get-OfKind $_ $kinds::Button | Where-Object { (Get-Name $_) -eq 'Oui' } } | Select-Object -First 1 }

function Submit-Answer {
    foreach ($window in @(Get-MausWindow)) {
        $title = Get-Name $window
        $yes = Get-OfKind $window $kinds::Button | Where-Object { (Get-Name $_) -eq 'Oui' } | Select-Object -First 1
        if (-not $yes) { continue }
        if (-not $yes.Current.IsEnabled) {
            # La question du moteur ne répond que deux secondes après être passée devant : un vrai clic sur son titre, comme une personne.
            if ($title -match '^MAUS \(administrateur\)') { Set-Front $window }
            continue
        }
        if (Get-OfKind $window $kinds::Window | Where-Object { Get-OfKind $_ $kinds::Button | Where-Object { (Get-Name $_) -eq 'Oui' } }) { continue }
        Save-Screen 'question'
        if ($title -notmatch $expectedQuestions) { throw "Question inattendue : « $title »" }
        $answer = if ($title -in $script:non) { 'Non' } else { 'Oui' }
        Write-Host "question : « $title » -> $answer"
        Push-Button $(if ($answer -eq 'Non') { Get-OfKind $window $kinds::Button | Where-Object { (Get-Name $_) -eq 'Non' } | Select-Object -First 1 } else { $yes })
        Start-Sleep -Milliseconds 800
        return
    }
}

function Wait-For([string]$What, [int]$Seconds, [scriptblock]$Look, [switch]$Answering) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        if ($script:maus.HasExited) { throw "MAUS s'est arrêté tout seul (code $($script:maus.ExitCode)) en attendant : $What" }
        if ($Answering) { Submit-Answer }
        $found = & $Look
        if ($found) { Write-Host "$What : après $([int]$watch.Elapsed.TotalSeconds) s"; return $found }
        if ($watch.Elapsed.TotalSeconds -ge $Seconds) { Save-Screen 'bloque'; throw "Pas vu après $Seconds s : $What" }
        Start-Sleep -Milliseconds 700
    }
}

# ---- Relire Windows sans MAUS ----

# « HKCU » est toujours le profil de la personne qui a ouvert MAUS, pas celui de ce script.
function Open-Key([string]$Hive, [string]$Path) {
    $root = if ($Hive -eq 'HKLM') { [Microsoft.Win32.RegistryHive]::LocalMachine } elseif ($script:personne) { $Path = "$($script:personne.Sid)\$Path"; [Microsoft.Win32.RegistryHive]::Users } else { [Microsoft.Win32.RegistryHive]::CurrentUser }
    [Microsoft.Win32.RegistryKey]::OpenBaseKey($root, [Microsoft.Win32.RegistryView]::Registry64).OpenSubKey($Path)
}

function Read-Raw($Open, [string]$Name) {
    $raw = $Open.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    if ($null -eq $raw) { $null } elseif ($raw -is [byte[]]) { [Convert]::ToHexString($raw) } elseif ($raw -is [string[]]) { $raw -join "`0" } else { [string]$raw }
}

function Read-Setting($Key) {
    switch ($Key.kind) {
        'Registry' {
            $open = Open-Key $Key.hive $Key.path
            if (-not $open) { return $null }
            return Read-Raw $open $Key.name
        }
        'ScheduledTask' {
            $task = Get-ScheduledTask -TaskPath $Key.path -TaskName $Key.name -ErrorAction SilentlyContinue
            if (-not $task) { return $null }
            return [string][int]($task.State -ne 'Disabled')
        }
        'ActivePowerScheme' { return ([regex]::Match((powercfg /getactivescheme | Out-String), '[0-9a-fA-F-]{36}').Value) }
        'SystemParameter' { $value = 0; $null = [Essai.Ecran]::SystemParametersInfo([uint32]$Key.spiGet, 0, [ref]$value, 0); return [string][int]($value -ne 0) }
        'MinimizeAnimation' { $value = [Essai.Ecran+Animation]::new(); $value.Size = 8; $null = [Essai.Ecran]::SystemParametersInfo(0x48, 8, [ref]$value, 0); return [string][int]($value.MinAnimate -ne 0) }
        default { return "genre inconnu : $($Key.kind)" }
    }
}

function Test-Same($Now, $Wanted) {
    if ($null -eq $Wanted -or $null -eq $Now) { return ($null -eq $Wanted) -and ($null -eq $Now) }
    $a = 0L; $b = 0L
    if ([long]::TryParse($Now, [ref]$a) -and [long]::TryParse($Wanted.data, [ref]$b)) { return ($a -band 0xFFFFFFFFL) -eq ($b -band 0xFFFFFFFFL) }
    return $Now.Trim() -ieq $Wanted.data.Trim()
}

function Get-KeyText($Key) { if ($Key.kind -eq 'Registry') { "$($Key.hive)\$($Key.path)\$($Key.name)" } else { "$($Key.kind) $($Key.path)$($Key.name)" } }

function Get-Session {
    if (-not (Test-Path $journal)) { return }
    foreach ($file in Get-ChildItem $journal -Filter *.json -File | Sort-Object Name) {
        foreach ($attempt in 1..5) {
            try { Get-Content -Raw -Encoding UTF8 -LiteralPath $file.FullName -ErrorAction Stop | ConvertFrom-Json; break }
            catch { if ($attempt -eq 5) { throw }; Start-Sleep -Milliseconds 300 }
        }
    }
}

# Tout ce que MAUS a le droit de changer (sa liste blanche, SettingAllowlist.cs), genre et contenu, lu sans lui.
$zones = @(
    'SOFTWARE\Policies\Microsoft', 'SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System', 'SOFTWARE\Microsoft\WindowsUpdate\UX\Settings',
    'SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon', 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows',
    'SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows', 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options',
    'SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options', 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore',
    'SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching', 'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved',
    'SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management', 'SYSTEM\CurrentControlSet\Control\Session Manager\Power',
    'SYSTEM\CurrentControlSet\Control\CI\Config', 'SYSTEM\CurrentControlSet\Control\GraphicsDrivers' | ForEach-Object { "HKLM|$_" }
    'wuauserv', 'UsoSvc', 'WaaSMedicSvc', 'BITS', 'CryptSvc', 'TrustedInstaller', 'Audiosrv', 'AudioEndpointBuilder', 'WSearch', 'WinDefend', 'mpssvc', 'BFE', 'wscsvc', 'SysMain', 'Dhcp', 'Dnscache' | ForEach-Object { "HKLM|SYSTEM\CurrentControlSet\Services\$_" }
    'Software\Policies\Microsoft', 'Software\Microsoft\Windows NT\CurrentVersion\Winlogon', 'Software\Microsoft\Siuf', 'Software\Microsoft\Windows\DWM',
    'Software\Microsoft\GameBar', 'Software\Microsoft\InputPersonalization', 'Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy',
    'Control Panel\International\User Profile', 'Control Panel\Desktop', 'System\GameConfigStore' | ForEach-Object { "HKCU|$_" }
    'AdvertisingInfo', 'ContentDeliveryManager', 'Explorer\Advanced', 'Explorer\StartupApproved', 'Explorer\VisualEffects', 'GameDVR', 'Privacy', 'SearchSettings', 'Themes\Personalize' | ForEach-Object { "HKCU|Software\Microsoft\Windows\CurrentVersion\$_" }
)
function Get-Photo {
    $table = @{}
    $left = [Collections.Generic.Queue[string]]::new([string[]]$zones)
    while ($left.Count) {
        $hive, $path = $left.Dequeue() -split '\|', 2
        try {
            $open = Open-Key $hive $path
            if (-not $open) { continue }
            foreach ($name in $open.GetValueNames()) { $table["$hive\$path\$name"] = "$($open.GetValueKind($name)) $(Read-Raw $open $name)" }
            foreach ($child in $open.GetSubKeyNames()) { $left.Enqueue("$hive|$path\$child") }
        }
        catch { Write-Host "  illisible sans MAUS : $hive\$path ($($_.Exception.GetType().Name))" }
    }
    $table
}
function Test-InZone([string]$Text) { @($zones | Where-Object { $Text.StartsWith(($_ -replace '\|', '\') + '\', [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0 }

# Ce que ces corrections doivent écrire, su d'avance et non lu dans le journal : une correction qui se tromperait de valeur se voit ici.
$known = @{
    'HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo\Enabled' = '0'
    'HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy\TailoredExperiencesWithDiagnosticDataEnabled' = '0'
    'HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SilentInstalledAppsEnabled' = '0'
    'HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SoftLandingEnabled' = '0'
    'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Start_IrisRecommendations' = '0'
    'HKCU\System\GameConfigStore\GameDVR_Enabled' = '0'
    'HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR\AppCaptureEnabled' = '0'
    'HKLM\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo\DisabledByGroupPolicy' = '1'
    'HKLM\SYSTEM\CurrentControlSet\Services\wuauserv\Start' = '3'
}

# Windows 11 récent refuse cette écriture, même en administrateur (vu le 26/12/2026). Les versions d'avant la 1.0.0 la cochaient d'avance :
# ce refus n'est pardonné que quand une version publiée corrige. Sinon, « (?!) » ne correspond à aucun titre.
$knownRefusal = if ($Ancienne) { '^Désactiver les Widgets( \(stratégie AllowNewsAndInterests\))?$' } else { '(?!)' }

# Chaque valeur du journal, relue dans Windows : « after » une fois corrigé, « before » une fois annulé.
function Compare-Session($Session, [string]$Side) {
    $good = 0; $refused = 0
    foreach ($entry in $Session.entries) {
        $text = Get-KeyText $entry.key
        if ($Side -eq 'after') {
            if ($entry.state -ne 'Applied' -and $entry.changeTitle -notmatch $knownRefusal) { Add-Ecart "$($entry.changeTitle) : correction pas faite ($($entry.state)) $($entry.error)" }
            # Une note « effet après redémarrage » est normale ; « Écrit, mais… » dit que Windows n'en tient pas compte.
            if ($entry.effectNote -match '^Écrit, mais') { Add-Ecart "$($entry.changeTitle) : $($entry.effectNote)" }
            # Second compte : la session est celle d'un autre, MAUS doit laisser de côté les réglages de profil.
            if ($Mode -eq 'sans-droits' -and ($entry.key.hive -eq 'HKCU' -or $entry.key.kind -in 'SystemParameter', 'MinimizeAnimation')) { Add-Ecart "$($entry.changeTitle) : réglage de profil changé ($text), alors que la session est celle d'un autre compte" }
            if ($entry.key.kind -eq 'Registry') {
                # L'origine notée par MAUS est-elle celle que la photo a vue ?
                $was = [string]$script:photo[$text]
                $said = if ($entry.before) { "$($entry.before.kind) $($entry.before.data)" } else { '' }
                if (-not (Test-InZone $text)) { Add-Ecart "$text : MAUS l'a changé, et la photo de départ ne le couvrait pas" }
                elseif ($was -cne $said) { Add-Ecart "$($entry.changeTitle) : $text valait « $was » avant MAUS, son journal dit « $said »" }
            }
            if ($entry.state -eq 'Applied' -and $known[$text] -and (Read-Setting $entry.key) -ne $known[$text]) { Add-Ecart "$($entry.changeTitle) : $text vaut « $(Read-Setting $entry.key) », il fallait « $($known[$text]) »" }
        }
        # Écriture refusée par Windows : MAUS doit avoir laissé la valeur d'avant.
        $failed = $entry.state -eq 'Failed'
        $wanted = if ($failed) { $entry.before } else { $entry.$Side }
        $expected = if ($Side -eq 'after') { 'Applied' } else { 'Reverted' }
        $now = Read-Setting $entry.key
        $same = (Test-Same $now $wanted) -and ($failed -or $entry.state -eq $expected)
        $before = if ($entry.before) { $entry.before.data } else { '(absente)' }
        $after = if ($entry.after) { $entry.after.data } else { '(absente)' }
        Write-Host ('  {0} {1} | {2} | avant {3} | corrigé {4} | lu maintenant {5} | {6} {7}' -f $(if (-not $same) { 'ÉCART ' } elseif ($failed) { 'refusé' } else { 'bon   ' }), $entry.changeTitle, (Get-KeyText $entry.key), $before, $after, $(if ($null -eq $now) { '(absente)' } else { $now }), $entry.state, $entry.error)
        if (-not $same) { Add-Ecart "$($entry.changeTitle) : $(Get-KeyText $entry.key) ne vaut pas ce qui est attendu ($Side, $($entry.state))" }
        elseif ($failed) { $refused++ } else { $good++ }
    }
    Write-Host "$good valeur(s) relue(s) dans Windows, comme attendu ($Side) ; $refused refusée(s) par Windows, restée(s) comme avant."
    if ($good -eq 0) { Add-Ecart "aucune valeur relue ($Side)" }
}

# Réglages ordinaires, lus avant d'ouvrir MAUS : ils doivent être revenus à la fin, que son journal dise vrai ou non.
$watched = @(
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo'; name = 'Enabled' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\Privacy'; name = 'TailoredExperiencesWithDiagnosticDataEnabled' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; name = 'SilentInstalledAppsEnabled' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; name = 'SoftLandingEnabled' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager'; name = 'SystemPaneSuggestionsEnabled' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'; name = 'Start_IrisRecommendations' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'System\GameConfigStore'; name = 'GameDVR_Enabled' }
    @{ kind = 'Registry'; hive = 'HKCU'; path = 'Software\Microsoft\Windows\CurrentVersion\GameDVR'; name = 'AppCaptureEnabled' }
    @{ kind = 'Registry'; hive = 'HKLM'; path = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'; name = 'EnableLUA' }
    @{ kind = 'Registry'; hive = 'HKLM'; path = 'SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU'; name = 'NoAutoUpdate' }
    @{ kind = 'Registry'; hive = 'HKLM'; path = 'SYSTEM\CurrentControlSet\Services\wuauserv'; name = 'Start' }
    @{ kind = 'Registry'; hive = 'HKLM'; path = 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'; name = 'SystemRestorePointCreationFrequency' }
    @{ kind = 'ActivePowerScheme' }
)
function Read-Watched { $table = [ordered]@{}; foreach ($key in $watched) { $table[(Get-KeyText $key)] = [string](Read-Setting $key) }; $table }

# Des branches entières du registre, avant et après : une clé créée par MAUS et laissée là se voit ici.
$branches = 'HKLM\SOFTWARE\Policies', 'HKCU\Software\Policies', 'HKCU\Control Panel', 'HKCU\System\GameConfigStore', 'HKCU\Software\Microsoft\GameBar',
    'HKCU\Software\Microsoft\Siuf', 'HKCU\Software\Microsoft\InputPersonalization', 'HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo',
    'HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager', 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced',
    'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects', 'HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR',
    'HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy', 'HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings',
    'HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize', 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies'

function Read-Branch {
    $table = @{}
    $file = Join-Path ([IO.Path]::GetTempPath()) 'essai-branche.reg'
    foreach ($branch in $branches | ForEach-Object { if ($script:personne) { $_ -replace '^HKCU\\', "HKU\$($script:personne.Sid)\" } else { $_ } }) {
        if (-not (Test-Path "Registry::$($branch -replace '^HKU\\', 'HKEY_USERS\')")) { continue }
        $null = reg.exe export $branch $file /y
        if ($LASTEXITCODE -ne 0) { throw "branche illisible : $branch" }
        $key = $null
        foreach ($line in Get-Content -LiteralPath $file -Encoding Unicode) {
            if ($line -match '^\[(.+)\]$') { $key = $Matches[1]; $table[$key] = '' } elseif ($key -and $line) { $table[$key] += "$line`n" }
        }
    }
    $table
}

function Compare-Branch($Before, $After) {
    $touched = @(Get-Session | ForEach-Object { $_.entries } | Where-Object { $_.key.kind -eq 'Registry' } | ForEach-Object { $(if ($_.key.hive -eq 'HKLM') { 'HKEY_LOCAL_MACHINE\' } elseif ($script:personne) { "HKEY_USERS\$($script:personne.Sid)\" } else { 'HKEY_CURRENT_USER\' }) + $_.key.path } | Sort-Object -Unique)
    Write-Host "Clés touchées par MAUS : $($touched.Count). Branches relues : $($Before.Count) clés avant, $($After.Count) après."
    foreach ($key in @($Before.Keys) + @($After.Keys) | Sort-Object -Unique) {
        if ($Before.ContainsKey($key) -and $After.ContainsKey($key) -and $Before[$key] -eq $After[$key]) { continue }
        $byMaus = @($touched | Where-Object { $_ -ieq $key -or $_.StartsWith("$key\", [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
        if (-not $Before.ContainsKey($key)) {
            # Vide, elle ne change rien à Windows : dite, sans compter comme un écart. Avec une valeur dedans, c'est un écart.
            if ($byMaus -and $After[$key] -eq '') { $script:notes.Add("clé vide laissée par MAUS : $key") }
            elseif ($byMaus) { Add-Ecart "clé laissée par MAUS, avec des valeurs : $key" }
            else { Write-Host "  clé apparue, pas à MAUS : $key" }
            continue
        }
        if (-not $After.ContainsKey($key)) { if ($byMaus) { Add-Ecart "clé disparue : $key" } else { Write-Host "  clé disparue, pas à MAUS : $key" }; continue }
        $lines = Compare-Object @($Before[$key] -split "`n") @($After[$key] -split "`n") | ForEach-Object { "$(if ($_.SideIndicator -eq '=>') { 'après' } else { 'avant' }) $($_.InputObject)" }
        Write-Host "  clé changée$(if ($byMaus) { ' (MAUS y a écrit : comparer avec les valeurs ci-dessus)' }) : $key"
        $lines | Select-Object -First 8 | ForEach-Object { Write-Host "      $($_.Substring(0, [math]::Min(160, $_.Length)))" }
    }
}

# ---- Les gestes ----

function Start-Maus {
    $program = Join-Path $installed 'MAUS.exe'
    if ($script:identite) { Start-AsPerson $program } else { Start-Process -FilePath $program -PassThru }
}

function Install-Maus([string]$Folder) {
    $setup = @(Get-ChildItem -LiteralPath $Folder -Filter 'MAUS-*-installation.exe' -File)
    if ($setup.Count -ne 1) { throw "Un seul installateur attendu dans $Folder, $($setup.Count) trouvé(s)" }
    $program = Start-Process -FilePath $setup[0].FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
    $null = $program.Handle
    if (-not $program.WaitForExit(600000)) { throw "$($setup[0].Name) : pas fini après dix minutes" }
    if ($program.ExitCode -ne 0) { throw "$($setup[0].Name) : code $($program.ExitCode)" }
    $version = (Get-Item (Join-Path $installed 'MAUS.exe')).VersionInfo.ProductVersion
    Write-Host "Installé : $($setup[0].Name), MAUS $version"
    if ($setup[0].Name -ne "MAUS-$(($version -split '\+')[0])-installation.exe") { throw "le MAUS installé ($version) n'est pas celui de $($setup[0].Name)" }
}

function Open-Maus {
    $script:maus = Start-Maus
    $null = $script:maus.Handle
    $elevated = Test-Elevated $script:maus
    Write-Host "MAUS ouvert : processus $($script:maus.Id), droits administrateur : $elevated"
    if ($elevated -ne $(if ($Mode -in 'avec-droits', 'verdicts') { 'oui' } else { 'non' })) { Add-Ecart "droits administrateur de la fenêtre : $elevated, ce n'est pas ce que cet essai voulait" }
    $first = Wait-For 'première fenêtre' 90 { if ($w = Find-Item $kinds::CheckBox "^J.ai lu ces avertissements") { $w } elseif ($h = Find-ById 'TestButton') { $h } elseif ($h = Find-Result) { $h } }
    if ($first.Current.ControlType -eq $kinds::CheckBox) {
        Save-Screen 'bienvenue'
        $first.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        Push-Button (Wait-For 'bouton Continuer' 10 { Find-Button '^Continuer$' })
    }
    $null = Wait-For 'accueil' 90 { if ($h = Find-ById 'TestButton') { $h } else { Find-Result } }
    Start-Sleep -Seconds 4
    Save-Screen 'accueil'
}

function Start-Test {
    Push-Button (Wait-For 'bouton « Tester mon PC »' 30 { Find-Button '^(Tester mon PC|Refaire le test)$' })
    Start-Sleep -Seconds 6
    Save-Screen 'test-en-cours'
    $null = Wait-For 'fin du test' 420 { if (-not (Find-ById 'StopButton')) { Find-Result } }
    Start-Sleep -Seconds 2
    Save-Screen 'constat'
    Write-Host "Constat : $(Get-Name (Find-Result))"
}

$taste = 'animation|\bombres?\b|transparen|Widgets|Vue des tâches|\bjeux?\b|fondu|disparition progressive|défilement doux|Peek|miniatures de la barre|bouton Xbox'

# « Réparer » ou « Optimiser », jusqu'à l'écran de fin ; rend la séance écrite dans le journal, ou rien s'il n'y a rien à faire.
function Start-Fix([string]$Family) {
    $noun = if ($Family -eq 'Réparer') { 'réparation' } else { 'optimisation' }
    $button = Find-Button "^(Faire \d+ ${noun}s?|$Family( \(\d+\))?)$"
    if (-not $button) { Write-Host "« $Family » : rien à faire ici."; return }
    $before = @(Get-Session | ForEach-Object { $_.id })
    Push-Button $button
    $go = Wait-For 'feuille à cocher' 420 { Find-Button "^$Family maintenant$" } -Answering
    Save-Screen "feuille-$noun"
    Show-Engine $separate
    $boxes = @(foreach ($window in Get-MausWindow) { Get-OfKind $window $kinds::CheckBox })
    $checked = @($boxes | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On } | ForEach-Object { Get-Name $_ })
    Write-Host "Feuille : $($boxes.Count) case(s), $($checked.Count) cochée(s)"
    # Sur un Windows neuf, rien de ce qui est affaire de goût n'est coché d'avance (critère 6). Les versions d'avant la 1.0.0 en cochaient.
    if (-not $Ancienne) { $checked | Where-Object { $_ -match $taste } | ForEach-Object { Add-Ecart "« $_ » : affaire de goût, et pourtant cochée d'avance" } }
    if (-not $script:photo) { $script:photo = Get-Photo; Write-Host "Photo sans MAUS, avant la première correction : $($script:photo.Count) valeurs" }
    Push-Button $go
    Start-Sleep -Seconds 2
    $end = Wait-For "fin : $noun" 600 { if ($d = Find-Item $kinds::Text "^C'est (fait|terminé)$") { $d } else { Find-Result } } -Answering
    Start-Sleep -Seconds 2
    Save-Screen "fini-$noun"
    $title = Get-Name $end
    $new = @(Get-Session | Where-Object { $_.id -notin $before })
    if ($new.Count -ne 1) { Add-Ecart "« $Family » : une séance attendue dans le journal, $($new.Count) trouvée(s)"; return }
    Write-Host "Séance $($new[0].id), MAUS $($new[0].mausVersion), $($new[0].entries.Count) valeur(s). Point de restauration : $(if ($new[0].restorePoint) { 'oui' } else { $new[0].restorePointNote })"
    Compare-Session $new[0] 'after'
    # Ce que ces machines neuves ont toujours à corriger (sept passages, le 26/12/2026) : absent de la séance, MAUS ne l'a pas vu.
    $due = if ($Family -eq 'Réparer') { 'HKLM\SYSTEM\CurrentControlSet\Services\wuauserv\Start' }
        else {
            'HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection\LimitDumpCollection'
            if ($Mode -ne 'sans-droits') { 'HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\SilentInstalledAppsEnabled', 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Start_IrisRecommendations' }
        }
    $seen = @($new[0].entries | ForEach-Object { Get-KeyText $_.key })
    foreach ($name in $due) { if ($name -notin $seen) { Add-Ecart "« $Family » : $name était à corriger, et n'est pas dans la séance" } }
    # Fait = coché : rien de moins, rien de plus.
    $done = @($new[0].entries | Where-Object { $_.state -eq 'Applied' } | ForEach-Object { $_.changeTitle -replace '[\u00A0\u202F]', ' ' -replace '\u2019', "'" } | Sort-Object -Unique)
    foreach ($name in $checked) { if ($name -notin $done -and $name -notmatch $knownRefusal) { Add-Ecart "« $name » : cochée sur la feuille, et pas faite d'après le journal" } }
    foreach ($name in $done) { if ($name -notin $checked) { Add-Ecart "« $name » : faite d'après le journal, sans avoir été cochée" } }
    # « C'est terminé » : une correction a échoué, est sans effet, ou n'a pas pu être vérifiée.
    $refusal = @($new[0].entries | Where-Object { $_.state -ne 'Applied' -and $_.changeTitle -match $knownRefusal }).Count -gt 0
    Write-Host "MAUS a dit : « $title »"
    if ($title -ne $(if ($refusal) { "C'est terminé" } else { "C'est fait" })) { Add-Ecart "« $Family » : MAUS finit par « $title »" }
    if (-not $new[0].restorePoint -and -not $script:non -and (Get-CimClass -Namespace root/default -ClassName SystemRestore -ErrorAction SilentlyContinue)) { Add-Ecart "« $Family » : pas de point de restauration, alors que ce Windows sait en faire" }
    $new[0]
}

function Wait-Undone([string[]]$Open) {
    try { $id = Wait-For 'annulation notée dans le journal' 240 { Get-Session | Where-Object { $_.id -in $Open -and $_.revertedAt } | Select-Object -First 1 | ForEach-Object { $_.id } } -Answering }
    catch {
        Get-Session | Where-Object { $_.id -in $Open } | ForEach-Object { $_.entries } | Where-Object { $_.state -notin 'Reverted', 'Failed' } | ForEach-Object { Add-Ecart "$($_.changeTitle) : pas annulée ($($_.state)) $($_.error)" }
        throw
    }
    $null = Wait-For "fin de l'annulation" 420 { if ($v = Find-Result) { $v } else { Find-Item $kinds::Edit '.' } }
    Start-Sleep -Seconds 3
    Save-Screen 'annule'
    Write-Host "Séance annulée : $id. Constat : $(Get-Name (Find-Result))"
    Compare-Session (Get-Session | Where-Object { $_.id -eq $id }) 'before'
}

function Undo-FromHome($Session) {
    Push-Button (Wait-For 'bouton « Annuler »' 30 { Find-Button '^Annuler (cette|ces) (réparation|optimisation)s?$' })
    Wait-Undone $Session.id
}

function Open-Tab([string]$Name) {
    (Wait-For "page $Name" 30 { Find-Item $kinds::TabItem "^$Name$" }).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Seconds 2
}

# De l'accueil à la page « Historique ». Sans droits, MAUS n'y montre d'abord que « Voir mes corrections », qui les demande.
function Open-History {
    $way = Wait-For "chemin vers l'Historique" 60 { if ($b = Find-Button "^Voir l'Historique$") { $b } else { Find-Button "^Plus d'outils$" } }
    Push-Button $way
    if ((Get-Name $way) -ne "Voir l'Historique") { Open-Tab 'Historique' }
    $button = Wait-For "bouton de l'Historique" 90 { if ($b = Find-Button '^Annuler cette séance') { $b } else { Find-Button '^Voir mes corrections$' } }
    if ((Get-Name $button) -eq 'Voir mes corrections') {
        Save-Screen 'historique-sans-droits'
        Push-Button $button
        $null = Wait-For 'bouton « Annuler cette séance »' 120 { Find-Button '^Annuler cette séance' } -Answering
    }
}

# Toutes les séances données, une par une, depuis « Historique ».
function Undo-FromHistory([string[]]$Ids) {
    Open-History
    foreach ($turn in 1..$Ids.Count) {
        $open = @(Get-Session | Where-Object { $_.id -in $Ids -and -not $_.revertedAt } | ForEach-Object { $_.id })
        $null = Wait-For "bouton de l'Historique" 90 { Find-Button '^Annuler cette séance' }
        Save-Screen 'historique'
        # Seule la question « Annuler ? » dit que MAUS a pris la demande. Pendant qu'il vérifie le PC après l'annulation d'avant, il répond
        # « attendez ». Selon sa version, il garde la demande, le dit et pose la question de lui-même à la fin, ou il l'oublie sans un mot. Une
        # personne regarde, attend et recommence ; mais elle ne reclique pas quand MAUS vient de promettre la question.
        $lost = 0
        foreach ($attempt in 1..12) {
            $button = Wait-For 'bouton « Annuler cette séance », ou question' 60 { if ($q = Find-Question) { $q } else { Find-Button '^Annuler cette séance' } }
            if ($asked = Find-Question) { break }
            # La question s'ouvre à cet instant : le bouton refuse le clic, et le tour suivant la trouve.
            try { Push-Button $button } catch [System.Windows.Automation.ElementNotEnabledException], [System.Windows.Automation.ElementNotAvailableException] { continue }
            Start-Sleep -Seconds 2
            if ($asked = Find-Question) { break }
            $said = try { ((Find-Item $kinds::Edit '^Résultat de la dernière annulation$').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -split "`n")[0].Trim() } catch { '' }
            if ($attempt -eq 1) { Save-Screen 'attendre' }
            if ($said -match 'Votre dernière demande est gardée') {
                # Recliquer cacherait une promesse non tenue : la question doit venir toute seule, sinon l'essai s'arrête.
                Write-Host "MAUS a répondu : « $said »"
                $asked = Wait-For 'question gardée, posée par MAUS sans autre clic' 420 { Find-Question }
                break
            }
            Start-Sleep -Seconds 10
            # La question peut venir après, sur une machine lente : cliquer encore ferait une seconde demande.
            if ($asked = Find-Question) { break }
            if ($said -match 'en cours : attendez') { Write-Host "MAUS a répondu : « $said »"; continue }
            $lost++
            Write-Host "clic perdu ($lost) : ni question, ni « attendez »"
            if ($lost -eq 3) { break }
        }
        if ($lost) { $script:notes.Add("« Annuler cette séance » : $lost clic(s) sans réponse de MAUS, ni question, ni « attendez »") }
        if (-not $asked) { throw "« Annuler cette séance » : $attempt clics, dont $lost perdus, et MAUS n'a jamais posé sa question" }
        Wait-Undone $open
        Show-Engine $separate
    }
}

# Windows refuse les droits : MAUS doit le dire, en une phrase, et ne rien écrire.
function Test-Refusal {
    $before = @(Get-Session).Count
    $button = Find-Button '^(Faire \d+ réparations?|Réparer( \(\d+\))?)$'
    if (-not $button) { Add-Ecart '« Réparer » : bouton absent, alors que le service Windows Update est désactivé'; return }
    $script:photo = Get-Photo
    Push-Button $button
    $said = Wait-For 'phrase du refus' 240 { Find-Item $kinds::Text "[Rr]ien n'a été changé" }
    Save-Screen 'refus'
    Write-Host "MAUS a dit : « $(Get-Name $said) »"
    if ((Get-Name $said) -notmatch 'règle de ce PC' -or (Get-Name $said) -match 'réessayez|redémarrez') { Add-Ecart 'droits refusés par une règle du PC : la phrase de MAUS ne le dit pas' }
    Show-Engine 0
    if (@(Get-Session).Count -ne $before) { Add-Ecart 'droits refusés, et pourtant une séance de corrections est notée' }
}

# De l'écran de fin au constat, sans rien annuler. La 0.8.8 n'a que « Refaire le test » pour y revenir.
function Reset-Home {
    Push-Button (Wait-For "bouton pour revenir au constat" 30 { if ($b = Find-Button "^Voir ce qu'il reste$") { $b } else { Find-Button '^Refaire le test$' } })
    Start-Sleep -Seconds 2
    $null = Wait-For 'retour au constat' 420 { if (-not (Find-ById 'StopButton')) { Find-Result } }
    Start-Sleep -Seconds 2
}

# ---- Quand ça se passe mal ----

function Get-Answer($Window, [string]$Answer) { Get-OfKind $Window $kinds::Button | Where-Object { (Get-Name $_) -eq $Answer -and $_.Current.IsEnabled } | Select-Object -First 1 }

# Une question précise, sans y répondre : l'essai choisit l'instant.
function Wait-Question([string]$Title) { Wait-For "question « $Title »" 120 { Get-MausWindow | Where-Object { (Get-Name $_) -eq $Title -and (Get-Answer $_ 'Oui') } | Select-Object -First 1 } }

# « Non » à la protection du système, puis « Non » à la suite sans point de restauration : rien n'est écrit, et MAUS le dit. Une seconde fois,
# « Non », puis « Oui » : la réparation se fait sans point de restauration, et s'annule quand même.
function Test-NoRestorePoint {
    $before = @(Get-Session).Count
    Push-Button (Wait-For '« Réparer »' 30 { Find-Button '^(Faire \d+ réparations?|Réparer( \(\d+\))?)$' })
    $go = Wait-For 'feuille à cocher' 420 { Find-Button '^Réparer maintenant$' } -Answering
    $script:photo = Get-Photo
    $script:non = 'Protection du système coupée', 'Point de restauration impossible'
    Push-Button $go
    $said = Wait-For 'réponse de MAUS, après deux « Non »' 240 { Find-Item $kinds::Text "Aucune correction n'a été appliquée" } -Answering
    Save-Screen 'deux-fois-non'
    Write-Host "MAUS a dit : « $(Get-Name $said) »"
    if (@(Get-Session).Count -ne $before) { Add-Ecart 'deux fois « Non », et pourtant une séance de corrections est notée' }
    $now = Get-Photo
    foreach ($name in @(@($script:photo.Keys) + @($now.Keys) | Sort-Object -Unique | Where-Object { [string]$script:photo[$_] -cne [string]$now[$_] })) {
        Write-Host "  changé pendant ces deux « Non » : $name"
        if ($name -match '\\(Policies|Services\\wuauserv)\\') { Add-Ecart "deux fois « Non », et pourtant $name a changé" }
    }
    $script:non = @('Protection du système coupée')
    $repair = Start-Fix 'Réparer'
    $script:non = @()
    if (-not $repair) { Add-Ecart '« Réparer » : rien à faire la seconde fois'; return }
    if ($repair.restorePoint -or $repair.restorePointNote -notmatch 'a choisi de continuer') { Add-Ecart "réparation sans point de restauration : le journal dit « $($repair.restorePointNote) »" }
    Undo-FromHome $repair
}

# Le moteur est figé dès que le journal, sur le disque, ressemble à ce que $Look attend ; il écrit une valeur en quelques millisecondes, et un
# script ne peut pas viser entre deux écritures autrement. Rend la séance telle qu'elle est sur le disque à cet instant.
function Suspend-Engine([string[]]$Known, [scriptblock]$Look) {
    $engine = Get-Process MAUS | Where-Object { $_.Id -ne $script:maus.Id } | Select-Object -First 1
    if (-not $engine) { throw 'moteur administrateur introuvable' }
    $null = $engine.Handle
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt 300) {
        if ($script:maus.HasExited) { throw "MAUS s'est arrêté tout seul (code $($script:maus.ExitCode)) pendant les corrections" }
        $file = if (Test-Path $journal) { [IO.Directory]::GetFiles($journal, '*.json') | Where-Object { [IO.Path]::GetFileNameWithoutExtension($_) -notin $Known } | Select-Object -First 1 }
        if (-not $file) { Start-Sleep -Milliseconds 5; continue }
        if ([Essai.Ecran]::NtSuspendProcess($engine.Handle) -ne 0) { throw 'Windows a refusé de figer le moteur' }
        $session = try { [IO.File]::ReadAllText($file) | ConvertFrom-Json } catch { $null }
        if ($session -and (& $Look $session)) { Write-Host "moteur figé, $($session.entries.Count) valeur(s) dans le journal : $(($session.entries | ForEach-Object { $_.state } | Group-Object | ForEach-Object { "$($_.Count) $($_.Name)" }) -join ', ')"; return @{ Engine = $engine; Session = $session } }
        $null = [Essai.Ecran]::NtResumeProcess($engine.Handle)
        Start-Sleep -Milliseconds 3
    }
    throw 'aucune correction notée dans le journal après cinq minutes'
}

# « Optimiser », jusqu'aux premières écritures. Rend le nombre de cases cochées et les séances déjà là.
function Start-Optimizing {
    $known = @(Get-Session | ForEach-Object { $_.id })
    Push-Button (Wait-For '« Optimiser »' 60 { Find-Button '^(Faire \d+ optimisations?|Optimiser( \(\d+\))?)$' })
    $go = Wait-For 'feuille à cocher' 420 { Find-Button '^Optimiser maintenant$' } -Answering
    $checked = @(foreach ($window in Get-MausWindow) { Get-OfKind $window $kinds::CheckBox | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On } }).Count
    Write-Host "Feuille : $checked case(s) cochée(s)"
    Push-Button $go
    @{ Checked = $checked; Known = $known }
}

# Ce que la coupure a laissé : chaque valeur « Applied » est en place, une valeur « Pending » est l'ancienne ou la nouvelle, rien d'autre.
function Compare-Cut($Session, [int]$Checked, [switch]$Closed) {
    foreach ($entry in $Session.entries) {
        $now = Read-Setting $entry.key
        $new = Test-Same $now $entry.after; $old = Test-Same $now $entry.before
        Write-Host "  $($entry.state) | $($entry.changeTitle) | $(Get-KeyText $entry.key) | $(if ($new) { 'corrigé' } elseif ($old) { 'origine' } else { "autre : $now" })"
        if ($entry.state -eq 'Applied' -and -not $new) { Add-Ecart "$($entry.changeTitle) : notée faite, et pas en place" }
        elseif (-not $new -and -not $old) { Add-Ecart "$($entry.changeTitle) : ni la valeur d'origine, ni la corrigée ($now)" }
    }
    $done = @($Session.entries | Where-Object { $_.state -eq 'Applied' } | ForEach-Object { $_.changeId } | Sort-Object -Unique).Count
    Write-Host "Coupé après $done correction(s) sur $Checked."
    # Fermé par la croix, MAUS dit que les suivantes ne seront « peut-être » pas faites : le moteur met un instant à voir la fenêtre fermée, et les
    # finit parfois toutes. Arrêté d'un coup, il ne peut pas les avoir finies.
    if ($done -lt 1 -or ($done -ge $Checked -and -not $Closed)) { Add-Ecart "la coupure n'est pas tombée au milieu : $done correction(s) sur $Checked" }
}

function Wait-NoMaus([string]$Why) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-Process MAUS -ErrorAction SilentlyContinue) -and $watch.Elapsed.TotalSeconds -lt 120) { Start-Sleep -Milliseconds 300 }
    if ($left = Get-Process MAUS -ErrorAction SilentlyContinue) { Add-Ecart "un MAUS.exe reste ouvert $Why"; $left | Stop-Process -Force } else { Write-Host "Plus aucun MAUS.exe $Why, après $([int]$watch.Elapsed.TotalSeconds) s." }
}

# Ce que l'accueil dit à la réouverture : une coupure pendant des corrections, avec le bouton vers l'Historique, ou plus rien.
function Test-CutNotice([bool]$Expected, [string]$When) {
    $said = Find-Item $kinds::Text "s'est arrêté avant la fin des corrections"
    if ($Expected -and -not $said) { Add-Ecart "$When, l'accueil ne dit pas que les corrections ont été coupées" }
    if ($Expected -and -not (Find-Item $kinds::Text '^Corrections interrompues')) { Add-Ecart "$When, l'accueil donne la coupure pour des corrections faites" }
    if ($Expected -and -not (Find-Button "^Voir l'Historique$")) { Add-Ecart "$When, l'accueil ne mène pas à l'Historique" }
    if (-not $Expected -and $said) { Add-Ecart "$When, l'accueil parle encore de la coupure : $(Get-Name $said)" }
}

# L'Historique, une fois lu, répond à cet avis.
function Test-CutAnswer([string]$When) {
    try { $null = Wait-For "réponse de l'Historique" 20 { Find-Item $kinds::Text 'celles qui ont été faites sont dans la liste' } } catch { Add-Ecart "$When, l'Historique ne dit pas ce que sont devenues les corrections coupées" }
}

# MAUS et son moteur arrêtés d'un coup, une valeur notée « à écrire » : c'est ce que laisse un PC éteint, sauf ce que Windows n'avait pas
# encore mis sur le disque. L'Historique doit nommer la correction coupée, vérifier sa valeur, et tout remettre.
function Test-KilledDuringFix {
    $run = Start-Optimizing
    Push-Button (Get-Answer (Wait-Question 'Protection du système coupée') 'Non')
    Push-Button (Get-Answer (Wait-Question 'Point de restauration impossible') 'Oui')
    $cut = Suspend-Engine $run.Known { param($s) @($s.entries | Where-Object { $_.state -eq 'Applied' }).Count -ge 3 -and @($s.entries | Where-Object { $_.state -eq 'Pending' }).Count }
    $script:maus, $cut.Engine | Stop-Process -Force
    Wait-NoMaus "après l'arrêt d'un coup"
    $session = Get-Session | Where-Object { $_.id -eq $cut.Session.id }
    Compare-Cut $session $run.Checked
    $broken = @($session.entries | Where-Object { $_.state -eq 'Pending' })[0]
    if (-not $broken) { throw 'aucune correction interrompue dans le journal : la coupure est tombée à côté' }

    Open-Maus
    Test-CutNotice $true "après l'arrêt d'un coup"
    Open-History
    Save-Screen 'historique-coupe'
    Test-CutAnswer "après l'arrêt d'un coup"
    if (-not (Find-Item $kinds::Text 'interrompue : à vérifier$')) { Add-Ecart "l'Historique ne dit pas que cette séance a été interrompue" }
    $fold = Wait-For '« Corrections de cette séance »' 30 { if ($g = Find-Item $kinds::Group '^Corrections de cette séance') { $g } else { Find-Button '^Corrections de cette séance' } }
    if ($fold.Current.ControlType -eq $kinds::Group) { $fold.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand() } else { $fold.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
    $title = $broken.changeTitle -replace '[\u00A0\u202F]', ' ' -replace '\u2019', "'"
    $undo = Wait-For '« Annuler cette correction »' 30 { Find-Button "^Annuler cette correction : $([regex]::Escape($title))" }
    Save-Screen 'corrections-de-la-seance'
    if (-not (Find-Item $kinds::Text "^$([regex]::Escape($title)).*interrompue : peut-être appliquée")) { Add-Ecart "« $title » n'est pas dite « interrompue » dans sa séance" }
    Push-Button $undo
    $mine = { (Get-Session | Where-Object { $_.id -eq $session.id }).entries | Where-Object { $_.changeId -eq $broken.changeId } }
    $null = Wait-For 'correction interrompue, vérifiée par MAUS' 240 { -not @(& $mine | Where-Object { $_.state -notin 'Reverted', 'Failed' }).Count } -Answering
    foreach ($entry in & $mine) {
        Write-Host "  $($entry.changeTitle) : $($entry.state) $($entry.error)"
        if (-not (Test-Same (Read-Setting $entry.key) $entry.before)) { Add-Ecart "$($entry.changeTitle) : interrompue, puis annulée, et la valeur d'origine n'est pas là" }
    }
    Start-Sleep -Seconds 3
    Save-Screen 'interrompue-annulee'
    Close-Maus
    # Les corrections faites avant la coupure s'annulent, elles aussi. L'Historique a été lu : l'accueil ne parle plus de la coupure.
    Open-Maus
    Test-CutNotice $false "après la lecture de l'Historique"
    Undo-FromHistory @($session.id)
    Close-Maus
}

# Quand le PC s'éteint, Windows peut arrêter le moteur avant la fenêtre. MAUS le dit, mais personne n'a le temps de le lire : l'ouverture suivante
# le redit.
function Test-EngineLostDuringFix {
    $run = Start-Optimizing
    Push-Button (Get-Answer (Wait-Question 'Protection du système coupée') 'Non')
    Push-Button (Get-Answer (Wait-Question 'Point de restauration impossible') 'Oui')
    $cut = Suspend-Engine $run.Known { param($s) @($s.entries | Where-Object { $_.state -eq 'Applied' }).Count -ge 3 }
    $cut.Engine | Stop-Process -Force
    $said = Wait-For 'ce que MAUS dit de son moteur arrêté' 120 { Find-Item $kinds::Text '^Les corrections ont été interrompues' } -Answering
    Save-Screen 'moteur-arrete'
    Write-Host "MAUS a dit : « $(Get-Name $said) »"
    # MAUS note cette erreur, et il le faut : elle ne compte pas à la fin de l'essai.
    $noted = @(foreach ($folder in (Join-Path $env:ProgramData 'MAUS\logs'), (Join-Path (Get-LocalFolder) 'MAUS\logs')) { if (Test-Path $folder) { Get-ChildItem $folder -Filter 'erreur-*.txt' -File } })
    if (-not @($noted | Where-Object { @(Get-Content -LiteralPath $_.FullName -Encoding UTF8)[1] -eq 'corrections' }).Count) { Add-Ecart "moteur arrêté pendant les corrections, et MAUS n'a pas noté l'erreur" }
    foreach ($file in $noted) { Get-Content -LiteralPath $file.FullName -Encoding UTF8 | Select-Object -First 6; Rename-Item -LiteralPath $file.FullName -NewName "attendue-$($file.Name)" }
    $session = Get-Session | Where-Object { $_.id -eq $cut.Session.id }
    Compare-Cut $session $run.Checked
    Close-Maus
    Open-Maus
    Test-CutNotice $true 'moteur arrêté avant la fenêtre'
    Open-History
    Test-CutAnswer 'moteur arrêté avant la fenêtre'
    Close-Maus
    Open-Maus
    Test-CutNotice $false "moteur arrêté, puis la lecture de l'Historique"
    Undo-FromHistory @($session.id)
    Close-Maus
}

# La croix pendant les corrections, puis « Oui » à « Fermer MAUS ? » : la correction commencée va au bout, et rien ne reste à moitié.
function Test-ClosedDuringFix {
    $run = Start-Optimizing
    Push-Button (Get-Answer (Wait-Question 'Protection du système coupée') 'Oui')
    # Le point de restauration prend quelques secondes : la question s'ouvre pendant ce temps-là.
    $question = Wait-For 'question « Fermer MAUS ? »' 60 {
        $script:maus.Refresh()
        $null = $script:maus.CloseMainWindow()
        Start-Sleep -Seconds 1
        Get-MausWindow | Where-Object { (Get-Name $_) -match '^Fermer MAUS' -and (Get-Answer $_ 'Oui') } | Select-Object -First 1
    }
    Save-Screen 'fermer-pendant'
    if (-not (Find-Item $kinds::Text 'la correction commencée ira au bout, et les suivantes ne seront peut-être pas faites')) { Add-Ecart 'la croix pendant les corrections : la question ne dit pas ce qui va se passer' }
    $cut = Suspend-Engine $run.Known { param($s) @($s.entries | Where-Object { $_.state -eq 'Applied' }).Count -ge 3 }
    Push-Button (Get-Answer $question 'Oui')
    # La fenêtre se ferme pour de bon avant que le moteur ne reprenne : sinon, il lui répondrait encore.
    if (-not $script:maus.WaitForExit(30000)) { Add-Ecart 'MAUS, fermé par la croix, est encore là après 30 s' }
    $null = [Essai.Ecran]::NtResumeProcess($cut.Engine.Handle)
    Wait-NoMaus 'après la croix'
    if ($script:maus.ExitCode -ne 0) { Add-Ecart "MAUS, fermé pendant les corrections, a rendu le code $($script:maus.ExitCode)" }
    $session = Get-Session | Where-Object { $_.id -eq $cut.Session.id }
    Compare-Cut $session $run.Checked -Closed
    foreach ($entry in $session.entries) { if ($entry.state -eq 'Pending') { Add-Ecart "$($entry.changeTitle) : commencée, et pas menée au bout" } }
    Open-Maus
    Test-CutNotice $true 'après la croix'
    # Une annulation efface cette réponse : la lire avant.
    Open-History
    Test-CutAnswer 'après la croix'
    Save-Screen 'historique-ferme'
    Close-Maus
    Open-Maus
    Test-CutNotice $false "après la croix, puis la lecture de l'Historique"
    Undo-FromHistory @($session.id)
    Close-Maus
}

# ---- Ce que MAUS dit d'un réglage ----

# « Voir tout le détail », puis « Chercher un constat », comme une personne. Rend le verdict, « Constaté : » et le texte de la carte.
function Read-Finding([string]$Search, [string]$Title) {
    if ($all = Find-Button '^Voir tout le détail$') { Push-Button $all; Start-Sleep -Seconds 3 } else { Open-Tab 'Constats' }
    (Wait-For '« Chercher un constat »' 60 { Find-Item $kinds::Edit '^Chercher un constat$' }).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Search)
    Start-Sleep -Seconds 4
    Save-Screen 'constats'
    $texts = @(foreach ($window in Get-MausWindow) { Get-OfKind $window $kinds::Text | ForEach-Object { ((Get-Name $_) -replace '[\uE000-\uF8FF]', '').Trim() } }) | Where-Object { $_ }
    $at = [array]::IndexOf($texts, $Title)
    if ($at -lt 1) { throw "constat introuvable : $Title" }
    # Dans la carte : le module, le verdict, le titre, « Constaté : » et sa valeur, « Attendu : » et la sienne, puis l'explication.
    $found = [array]::IndexOf($texts, 'Constaté :', $at)
    $card = @{ Verdict = $texts[$at - 1]; Found = $(if ($found -gt 0) { $texts[$found + 1] }); Text = ($texts[$at..([math]::Min($texts.Count - 1, $at + 12))] -join ' | ') }
    Write-Host "« $Title » : $($card.Verdict) ; Constaté : $($card.Found)"
    Write-Host "  $($card.Text)"
    $card
}

function Test-Finding($Card, [string]$What, [string]$Verdict, [string]$Found, [string]$Text) {
    if ($Card.Verdict -notmatch $Verdict) { Add-Ecart "$What : le verdict est « $($Card.Verdict) »" }
    if ($Card.Found -notmatch $Found) { Add-Ecart "$What : MAUS a constaté « $($Card.Found) »" }
    if ($Text -and $Card.Text -notmatch $Text) { Add-Ecart "$What : il manque « $Text »" }
}

# Un réglage du pare-feu imposé à Windows (stratégie locale), et ce que Windows applique vraiment, relu sans MAUS.
function Set-FirewallPolicy([string]$Policy, [string]$Local, [string]$Expected) {
    Set-NetFirewallProfile -Name Public -Enabled $Local
    Set-NetFirewallProfile -PolicyStore localhost -Name Public -Enabled $Policy
    $null = gpupdate.exe /target:computer /force
    $applied = [string](Get-NetFirewallProfile -PolicyStore ActiveStore -Name Public).Enabled
    Write-Host "Pare-feu du réseau public : réglage local $Local, réglage imposé $Policy, appliqué par Windows : $applied ; EnableFirewall = $(Read-Setting @{ kind = 'Registry'; hive = 'HKLM'; path = 'SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile'; name = 'EnableFirewall' })"
    if ($applied -ne $Expected) { throw "Windows n'applique pas le réglage imposé du pare-feu : $applied, il fallait $Expected" }
}

function Test-Verdicts {
    $profiles = Get-NetFirewallProfile | Select-Object Name, Enabled
    Write-Host "Pare-feu avant : $(($profiles | ForEach-Object { "$($_.Name) $($_.Enabled)" }) -join ', ')"
    try {
        Set-NetFirewallProfile -Name Domain, Private -Enabled True
        Set-FirewallPolicy 'True' 'False' 'True'
        Start-Test
        Test-Finding (Read-Finding 'pare-feu' 'Pare-feu Windows') 'pare-feu coupé, puis allumé par un réglage imposé' '^Conforme$' '^activé pour tous les réseaux$'
        Set-FirewallPolicy 'False' 'True' 'False'
        Open-Tab 'Accueil'
        Start-Test
        Test-Finding (Read-Finding 'pare-feu' 'Pare-feu Windows') 'pare-feu allumé, puis coupé par un réglage imposé' '^(?!Conforme|Info)' '^coupé pour : réseau public \(café, hôtel\) \(réglage imposé à Windows\)$'
    }
    finally {
        Set-NetFirewallProfile -PolicyStore localhost -Name Public -Enabled NotConfigured
        $null = gpupdate.exe /target:computer /force
        foreach ($item in $profiles) { Set-NetFirewallProfile -Name $item.Name -Enabled $item.Enabled }
    }
    wevtutil.exe clear-log System
    if ($LASTEXITCODE -ne 0) { throw "journal Système : Windows a refusé de le vider (code $LASTEXITCODE)" }
    Open-Tab 'Accueil'
    Start-Test
    $today = (Get-Date).ToString('d', [Globalization.CultureInfo]'fr-FR')
    Test-Finding (Read-Finding 'écrans bleus' 'Écrans bleus (arrêts sur erreur système)') 'journal de Windows vidé' '^Info$' '^aucun en \d+ jours$' "Windows n'a de traces dans son journal Système que depuis le $([regex]::Escape($today))"
}

# Fermer comme avec la croix. MAUS demande avant s'il vérifie encore : l'essai répond « Non », attend, et recommence.
function Close-Maus {
    foreach ($attempt in 1..15) {
        $script:maus.Refresh()
        $null = $script:maus.CloseMainWindow()
        if ($script:maus.WaitForExit(12000)) { break }
        $question = Get-MausWindow | Where-Object { (Get-Name $_) -match '^Fermer MAUS' } | Select-Object -First 1
        if ($question) {
            if ($attempt -eq 1) { Save-Screen 'fermer' }
            Push-Button (Get-OfKind $question $kinds::Button | Where-Object { (Get-Name $_) -eq 'Non' } | Select-Object -First 1)
        }
        Start-Sleep -Seconds 10
    }
    if (-not $script:maus.HasExited) { Save-Screen 'pas-ferme'; Add-Ecart 'MAUS ne se ferme pas'; $script:maus.Kill() }
    elseif ($script:maus.ExitCode -ne 0) { Add-Ecart "MAUS s'est fermé avec le code $($script:maus.ExitCode)" }
    else { Write-Host 'MAUS fermé normalement.' }
    # Le moteur administrateur doit s'arrêter avec la fenêtre.
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-Process MAUS -ErrorAction SilentlyContinue) -and $watch.Elapsed.TotalSeconds -lt 100) { Start-Sleep -Milliseconds 500 }
    if ($left = Get-Process MAUS -ErrorAction SilentlyContinue) { Add-Ecart "un MAUS.exe reste ouvert après la fermeture ($(@($left).Count))"; $left | Stop-Process -Force }
    else { Write-Host "Plus aucun MAUS.exe, $([int]$watch.Elapsed.TotalSeconds) s après la fermeture de la fenêtre." }
}

# ---- L'essai ----

$system = Get-CimInstance Win32_OperatingSystem
"Machine : $($system.Caption) $($system.Version), $env:PROCESSOR_ARCHITECTURE, $([Environment]::ProcessorCount) processeurs"
"Contrôle de compte (EnableLUA) : $(Read-Setting @{ kind = 'Registry'; hive = 'HKLM'; path = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'; name = 'EnableLUA' })"
"Demande de Windows (ConsentPromptBehaviorAdmin) : $(Read-Setting @{ kind = 'Registry'; hive = 'HKLM'; path = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'; name = 'ConsentPromptBehaviorAdmin' }) (0 : les droits sont donnés sans rien demander)"
"Restauration du système : $(try { $null = Get-CimClass -Namespace root/default -ClassName SystemRestore -ErrorAction Stop; 'présente' } catch { 'absente' })"
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force -ErrorAction Stop } catch { "Taille de l'écran inchangée." }
if ($Mode -eq 'refus') { Set-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name ConsentPromptBehaviorUser -Value 0 -Type DWord }
if ($Mode -in 'comme-un-pc', 'disque-formate', 'accidents') { Set-SameAccount } elseif ($Mode -notin 'avec-droits', 'verdicts') { New-Person -Administrator:($Mode -eq 'sans-droits') }
Start-Sleep -Seconds 1
"Écran : $([System.Windows.Forms.Screen]::PrimaryScreen.Bounds)"

# En français, comme son auteur la lit : un choix d'affichage ordinaire, écrit avant la première ouverture.
$settings = Join-Path (Get-LocalFolder) 'MAUS\settings'
$null = New-Item -ItemType Directory -Force $settings
Set-Content -LiteralPath (Join-Path $settings 'preferences.json') -Value '{ "language": "fr" }' -Encoding utf8

# La panne à réparer : le service Windows Update désactivé (4), comme le font des scripts d'« optimisation ».
Set-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\wuauserv' -Name Start -Value 4 -Type DWord

$start = Read-Watched
$branchesBefore = Read-Branch
'Réglages lus avant MAUS :'; $start.GetEnumerator() | ForEach-Object { "  $($_.Key) = $(if ($_.Value -eq '') { '(absente)' } else { $_.Value })" }

try {
    if ($Mode -eq 'disque-formate') { $rootRights = Get-RootRights; Set-RootRights $formattedRights }
    if ($Mode -eq 'refus') {
        Install-Maus $Nouvelle
        Open-Maus
        Start-Test
        Test-Refusal
        Close-Maus
    }
    elseif ($Mode -eq 'accidents') {
        Install-Maus $Nouvelle
        Open-Maus
        Start-Test
        Test-NoRestorePoint
        # Protection du système encore coupée : sans point de restauration à attendre, les corrections commencent dès la réponse.
        Test-KilledDuringFix
        Open-Maus
        Start-Test
        Test-EngineLostDuringFix
        Open-Maus
        Start-Test
        Test-ClosedDuringFix
    }
    elseif ($Mode -eq 'verdicts') {
        Install-Maus $Nouvelle
        Open-Maus
        Test-Verdicts
        Close-Maus
    }
    elseif ($Ancienne) {
        Install-Maus $Ancienne
        Open-Maus
        Start-Test
        $sessions = @(foreach ($family in 'Réparer', 'Optimiser') { if ($session = Start-Fix $family) { $session }; if ($family -eq 'Réparer') { Reset-Home } })
        if ($sessions.Count -ne 2) { Add-Ecart "l'ancienne version devait réparer et optimiser : $($sessions.Count) séance(s)" }
        Close-Maus
        Install-Maus $Nouvelle
        $sessions | ForEach-Object { Compare-Session $_ 'after' }
        Open-Maus
        Undo-FromHistory @($sessions | ForEach-Object { $_.id })
        Close-Maus
    }
    else {
        # « Réparer » s'annule depuis l'accueil ; « Optimiser », depuis l'Historique, une fois MAUS fermé puis rouvert.
        Install-Maus $Nouvelle
        Open-Maus
        Start-Test
        if ($repair = Start-Fix 'Réparer') { Undo-FromHome $repair } else { Add-Ecart '« Réparer » : rien à faire, alors que le service Windows Update est désactivé' }
        $optimize = Start-Fix 'Optimiser'
        if (-not $optimize) { Add-Ecart '« Optimiser » : rien à faire' }
        Close-Maus
        if ($optimize) {
            Open-Maus
            Compare-Session $optimize 'after'
            Undo-FromHistory @($optimize.id)
            Close-Maus
        }
    }
}
catch {
    Add-Ecart $_.Exception.Message
    Write-Host $_.ScriptStackTrace
    if ($script:maus -and -not $script:maus.HasExited) { try { Save-Screen 'arret' } catch { } }
    Get-Process MAUS -ErrorAction SilentlyContinue | Stop-Process -Force
}
finally {
    # Les droits d'origine du disque reviennent toujours, même après un échec. MAUS n'avait pas à toucher à ceux du formatage.
    if ($rootRights) {
        $left = try { Get-RootRights } catch { $_.Exception.Message }
        try { Set-RootRights $rootRights } catch { Add-Ecart $_.Exception.Message }
        if ((Get-RightList $left) -ne (Get-RightList $formattedRights)) { Add-Ecart "droits de $env:SystemDrive\ : à la fin de l'essai, ce n'étaient plus ceux du formatage, mais « $left »" }
    }
}

$end = Read-Watched
foreach ($name in $start.Keys) { if ($start[$name] -ne $end[$name]) { Add-Ecart "$name valait « $($start[$name]) » avant MAUS, « $($end[$name]) » à la fin" } }

Compare-Branch $branchesBefore (Read-Branch)

# La photo de départ doit être revenue, valeur par valeur. Un réglage que MAUS n'a jamais noté est seulement dit, car Windows en change tout
# seul. Sauf dans les stratégies, les effets visuels et les réglages de l'Explorateur, où Windows n'a rien changé en seize passages
# (26/12/2026) : là, c'est un écart.
if ($script:photo) {
    $last = Get-Photo
    $written = @(Get-Session | ForEach-Object { $_.entries } | Where-Object { $_.key.kind -eq 'Registry' } | ForEach-Object { Get-KeyText $_.key } | Sort-Object -Unique)
    $changed = @(@($script:photo.Keys) + @($last.Keys) | Sort-Object -Unique | Where-Object { [string]$script:photo[$_] -cne [string]$last[$_] })
    Write-Host "Photo sans MAUS, à la fin : $($last.Count) valeurs, $($changed.Count) différente(s)."
    foreach ($name in $changed) {
        $line = "$name valait « $($script:photo[$name]) » avant la première correction, « $($last[$name]) » à la fin"
        if ($name -in $written -or $name -match '\\(Policies|Control Panel\\Desktop|DWM|Explorer\\(Advanced|VisualEffects)|Themes\\Personalize)\\') { Add-Ecart $line } else { Write-Host "  pas noté par MAUS : $($line.Substring(0, [math]::Min(300, $line.Length)))" }
    }
}

foreach ($folder in (Join-Path $env:ProgramData 'MAUS\logs'), (Join-Path (Get-LocalFolder) 'MAUS\logs')) {
    if (Test-Path $folder) { Get-ChildItem $folder -Filter 'erreur-*.txt' -File | ForEach-Object { Add-Ecart "MAUS a noté une erreur : $($_.Name)"; Get-Content -LiteralPath $_.FullName -Encoding UTF8 | Select-Object -First 60 } }
    # Fenêtre figée plus de cinq secondes : MAUS le note à part. Dit, sans compter : ces machines sont lentes.
    $frozen = Join-Path $folder 'interface-bloquee.txt'
    if (Test-Path $frozen) { $script:notes.Add("la fenêtre de MAUS s'est figée plus de cinq secondes : $frozen"); Get-Content -LiteralPath $frozen -Encoding UTF8 | Select-Object -First 60 }
}

if ($script:personne) { Stop-Process -Id $script:personne.Garde.Id -Force -ErrorAction SilentlyContinue }
$script:notes | ForEach-Object { "À noter : $_" }
if ($ecarts.Count) { $ecarts | Select-Object -First 30 | ForEach-Object { "::error title=Essai de réparation::$($_ -replace '\s+', ' ')" }; exit 1 }
if ($Mode -eq 'refus') { 'TOUT EST BON : Windows a refusé les droits, MAUS l''a dit, aucune correction n''est notée, et les réglages surveillés n''ont pas changé.' }
elseif ($Mode -eq 'accidents') { 'TOUT EST BON : point de restauration refusé, puis MAUS arrêté d''un coup, son moteur arrêté seul et MAUS fermé, en pleine correction ; il l''a dit, et tout est revenu.' }
elseif ($Mode -eq 'verdicts') { "TOUT EST BON : pare-feu imposé et journal de Windows vidé, MAUS dit ce qu'il en est." }
else { 'TOUT EST BON : testé, réparé, optimisé, annulé, et chaque réglage relu dans Windows.' }
exit 0
