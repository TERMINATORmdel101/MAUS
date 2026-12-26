; Installateur de MAUS (Inno Setup 7, https://jrsoftware.org/isinfo.php).
; Ne pas compiler à la main : installer\build-installer.ps1 publie l'application puis appelle ISCC avec
;   --define=AppVersion=<version de Directory.Build.props>  --define=SourceDir=<dossier publié>  --define=OutputDir=<sortie>
;
; Choix :
; - Program Files (protégé) : seul un administrateur peut y remplacer MAUS.exe, que MAUS relance avec les droits
;   administrateur. Ailleurs, MAUS prévient avant de les demander (ScheduledAudit.IsInProtectedFolder).
; - Application autonome (.NET inclus) : rien d'autre à installer.
; - Désinstallation : retire les fichiers, les raccourcis et la tâche planifiée « MAUS\WeeklyAudit » de MAUS.
;   Le journal des corrections (%ProgramData%\MAUS\journal) est gardé : il contient les valeurs d'origine des réglages
;   modifiés, utiles si MAUS est réinstallé pour annuler une correction. Sur demande seulement (réponse par défaut : Non),
;   elle retire aussi les sauvegardes de pilotes, les journaux de diagnostic et les fichiers temporaires. Voir [Code].

#ifndef AppVersion
  #error "AppVersion manquant : lancer installer\build-installer.ps1"
#endif
#ifndef SourceDir
  #error "SourceDir manquant : lancer installer\build-installer.ps1"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

[Setup]
; Identifiant fixe : ne jamais le changer, il relie les mises à jour et la désinstallation.
AppId={{6F3D5F82-4668-473E-9693-0114543FC242}
AppName=MAUS
AppVersion={#AppVersion}
AppVerName=MAUS {#AppVersion}
AppPublisher=Projet MAUS (open source)
AppPublisherURL=https://github.com/TERMINATORmdel101/MAUS
AppSupportURL=https://github.com/TERMINATORmdel101/MAUS/issues
AppUpdatesURL=https://github.com/TERMINATORmdel101/MAUS/releases
AppCopyright=Contributeurs de MAUS. Licence GPL-3.0-only.
AppComments={cm:MausAppComments}
VersionInfoVersion={#AppVersion}
VersionInfoProductName=MAUS
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription=Installation de MAUS
VersionInfoCompany=Projet MAUS (open source)
VersionInfoCopyright=Contributeurs de MAUS. Licence GPL-3.0-only.
DefaultDirName={autopf}\MAUS
; Program Files est une protection : seul un administrateur peut y modifier MAUS.
DisableDirPage=yes
DefaultGroupName=MAUS
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 11 23H2 (build 22631) ou plus récent, comme l'application.
MinVersion=10.0.22631
SetupIconFile=..\src\Maus.App\Assets\maus.ico
UninstallDisplayIcon={app}\MAUS.exe
UninstallDisplayName=MAUS
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=MAUS-{#AppVersion}-installation
; MAUS ouvert pendant l'installation ou la désinstallation : l'installateur demande de le fermer.
AppMutex=MAUS.FenetrePrincipale
CloseApplications=yes
ShowLanguageDialog=auto

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
; Fichiers de messages fournis avec Inno Setup (traductions officielles) ; « ptbr » : portugais du Brésil.
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
fr.MausAppComments=Audit, réparation et optimisation transparente de Windows 11. Conçu et codé avec Claude, une IA d'Anthropic.
en.MausAppComments=Transparent audit, repair and optimization of Windows 11. Designed and coded with Claude, an AI by Anthropic.
es.MausAppComments=Auditoría, reparación y optimización transparente de Windows 11. Diseñado y programado con Claude, una IA de Anthropic.
de.MausAppComments=Transparentes Audit, Reparatur und Optimierung von Windows 11. Entworfen und programmiert mit Claude, einer KI von Anthropic.
ptbr.MausAppComments=Auditoria, reparo e otimização transparentes do Windows 11. Projetado e programado com Claude, uma IA da Anthropic.
fr.MausComment=Audit, réparation et optimisation de Windows 11
en.MausComment=Audit, repair and optimization of Windows 11
es.MausComment=Auditoría, reparación y optimización de Windows 11
de.MausComment=Audit, Reparatur und Optimierung von Windows 11
ptbr.MausComment=Auditoria, reparo e otimização do Windows 11
fr.MausDeleteData=Supprimer aussi les sauvegardes de pilotes, les journaux de diagnostic et les fichiers temporaires de MAUS (%ProgramData%\MAUS) ?%n%nLes sauvegardes de pilotes peuvent peser plusieurs Go ; une fois supprimées, elles ne pourront plus servir à remettre un pilote. Le journal des corrections est gardé dans tous les cas.
en.MausDeleteData=Also delete the driver backups, diagnostic logs and temporary files of MAUS (%ProgramData%\MAUS)?%n%nDriver backups can take several GB, but they can then no longer be used to restore a driver. The journal of fixes is kept in any case.
es.MausDeleteData=¿Eliminar también las copias de seguridad de controladores, los registros de diagnóstico y los archivos temporales de MAUS (%ProgramData%\MAUS)?%n%nLas copias de controladores pueden ocupar varios GB; una vez eliminadas, ya no servirán para restaurar un controlador. El registro de correcciones se conserva en cualquier caso.
de.MausDeleteData=Auch die Treibersicherungen, die Diagnoseprotokolle und die temporären Dateien von MAUS (%ProgramData%\MAUS) löschen?%n%nTreibersicherungen können mehrere GB belegen, danach kann aber kein Treiber mehr damit wiederhergestellt werden. Das Korrekturprotokoll bleibt in jedem Fall erhalten.
ptbr.MausDeleteData=Excluir também os backups de drivers, os logs de diagnóstico e os arquivos temporários do MAUS (%ProgramData%\MAUS)?%n%nOs backups de drivers podem ocupar vários GB, mas depois não poderão mais ser usados para restaurar um driver. O registro de correções é mantido em qualquer caso.
fr.MausPawnIoStays=Le pilote PawnIO, qui sert aux mesures avancées, reste sur ce PC. D'autres logiciels peuvent l'utiliser (FanControl, LibreHardwareMonitor, OpenRGB). Pour le retirer, si plus rien ne s'en sert : Paramètres > Applications > Applications installées > PawnIO.
en.MausPawnIoStays=The PawnIO driver, used for advanced measurements, stays on this PC. Other programs may use it (FanControl, LibreHardwareMonitor, OpenRGB). To remove it, if nothing else needs it: Settings > Apps > Installed apps > PawnIO.
es.MausPawnIoStays=El controlador PawnIO, que sirve para las mediciones avanzadas, sigue en este PC. Otros programas pueden usarlo (FanControl, LibreHardwareMonitor, OpenRGB). Para quitarlo, si nada más lo necesita: Configuración > Aplicaciones > Aplicaciones instaladas > PawnIO.
de.MausPawnIoStays=Der Treiber PawnIO für die erweiterten Messungen bleibt auf diesem PC. Andere Programme können ihn verwenden (FanControl, LibreHardwareMonitor, OpenRGB). Zum Entfernen, wenn kein anderes Programm ihn mehr braucht: Einstellungen > Apps > Installierte Apps > PawnIO.
ptbr.MausPawnIoStays=O driver PawnIO, usado nas medições avançadas, permanece neste PC. Outros programas podem usá-lo (FanControl, LibreHardwareMonitor, OpenRGB). Para removê-lo, se nada mais precisar dele: Configurações > Aplicativos > Aplicativos instalados > PawnIO.

[Messages]
; Le journal reste après la désinstallation, mais c'est MAUS qui sait remettre les réglages : à dire avant, pas après.
; Les noms des boutons sont ceux de l'écran, dans chaque langue (InstallerTextsTests). « Tout annuler » d'abord : avec des
; corrections d'hier et d'aujourd'hui, l'autre bouton est affiché aussi et laisserait celles d'hier.
fr.ConfirmUninstall=Voulez-vous vraiment désinstaller %1 ?%n%nPour retrouver vos réglages d'origine, annulez d'abord vos corrections dans MAUS : « Plus d'outils » > « Historique » > « Toutes les fonctionnalités », puis « Tout annuler » ou, s'il n'est pas affiché, « Tout annuler d'aujourd'hui ».%n%nSi l'un des premiers boutons n'est pas affiché, passez au suivant.
en.ConfirmUninstall=Do you really want to uninstall %1?%n%nTo get your original settings back, first undo your fixes in MAUS: "More tools" > "History" > "All features", then "Undo everything" or, if it is not shown, "Undo all of today".%n%nIf one of the first buttons is not shown, go on to the next one.
es.ConfirmUninstall=¿Seguro que desea desinstalar %1?%n%nPara recuperar sus ajustes originales, deshaga primero sus correcciones en MAUS: «Más herramientas» > «Historial» > «Todas las funciones», y luego «Deshacer todo» o, si no aparece, «Deshacer todo lo de hoy».%n%nSi uno de los primeros botones no aparece, pase al siguiente.
de.ConfirmUninstall=Möchten Sie %1 wirklich deinstallieren?%n%nUm Ihre ursprünglichen Einstellungen zurückzuerhalten, machen Sie zuerst Ihre Korrekturen in MAUS rückgängig: „Weitere Werkzeuge“ > „Verlauf“ > „Alle Funktionen“, dann „Alles rückgängig machen“ oder, falls nicht angezeigt, „Alles von heute rückgängig machen“.%n%nWird eine der ersten Schaltflächen nicht angezeigt, gehen Sie zur nächsten über.
ptbr.ConfirmUninstall=Deseja realmente desinstalar %1?%n%nPara recuperar suas configurações originais, desfaça primeiro suas correções no MAUS: “Mais ferramentas” > “Histórico” > “Todos os recursos” e, em seguida, “Desfazer tudo” ou, se não aparecer, “Desfazer tudo de hoje”.%n%nSe um dos primeiros botões não aparecer, passe para o próximo.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Fichiers nommés d'après la version de .NET : une mise à jour doit retirer ceux de la version précédente.
Type: files; Name: "{app}\mscordaccore_amd64_amd64_*.dll"
; Jamais un dossier entier : installé ailleurs que dans Program Files (/DIR, winget --location), MAUS peut côtoyer un dossier « Assets »
; de la personne. Une image du benchmark qu'une version n'emploie plus se retire ici, par son nom.

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MAUS"; Filename: "{app}\MAUS.exe"; Comment: "{cm:MausComment}"
Name: "{autodesktop}\MAUS"; Filename: "{app}\MAUS.exe"; Tasks: desktopicon

[Run]
; MAUS s'ouvre sans droits administrateur (le moteur est lancé plus tard, à la demande, avec l'invite de Windows) : l'entrée
; postinstall est lancée avec les droits de l'utilisateur d'origine (comportement par défaut d'Inno Setup, runasoriginaluser).
Filename: "{app}\MAUS.exe"; Description: "{cm:LaunchProgram,MAUS}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Seulement la tâche de MAUS lui-même (créée par « Audit automatique chaque semaine ») ; sans elle, rien à faire.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""MAUS\WeeklyAudit"" /F"; Flags: runhidden; RunOnceId: "RetirerAuditHebdomadaire"

[Code]
// Hors mode silencieux : une question (réponse par défaut : Non) et un rappel. Le journal et les choix ne sont jamais touchés.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if (CurUninstallStep <> usPostUninstall) or UninstallSilent then
    Exit;

  Data := ExpandConstant('{commonappdata}\MAUS');
  if (DirExists(Data + '\pilotes') or DirExists(Data + '\logs') or DirExists(Data + '\tasks'))
    and (MsgBox(CustomMessage('MausDeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
  begin
    DelTree(Data + '\pilotes', True, True, True);
    DelTree(Data + '\logs', True, True, True);
    DelTree(Data + '\tasks', True, True, True);
  end;

  if RegKeyExists(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO') then
    MsgBox(CustomMessage('MausPawnIoStays'), mbInformation, MB_OK);
end;
