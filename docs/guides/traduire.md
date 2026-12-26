# Traduire MAUS

Pour l'IA (ou la personne) qui reprend MAUS. Le français est la source ; les langues sont l'anglais (`en`), l'espagnol (`es`), l'allemand (`de`) et le portugais du Brésil (`pt-BR`).
Les commandes et les pièges du code sont dans [changer-un-texte.md](changer-un-texte.md).

## Pas à pas

1. `dotnet run tools/i18n.cs -- missing en` donne en JSON les textes à traduire. Refais-le pour `es`, `de` et `pt-BR`.
2. Lis dans le code l'endroit où chaque texte s'affiche. Un mot seul (« Fréquence », « Annuler ») ne se traduit pas sans son contexte.
3. Cherche comment MAUS a déjà traduit les mêmes mots, dans chaque langue : `git grep -n "point de restauration" -- src/Maus.Core/Localization/i18n/de.json`. Cherche aussi le début de ta phrase : si une autre commence pareil en français, reprends ses mots.
4. Écris un fichier JSON par langue, hors du dépôt, en UTF-8 : clé = le français exact, valeur = la traduction.
5. `dotnet run tools/i18n.cs -- merge en fichier.json`, puis les autres langues.
6. `dotnet test tests/Maus.Core.Tests --filter "FullyQualifiedName~Localization"`
7. Fais relire (voir « Relecture »). Les essais ne voient pas un contresens.

## Règles

- Dis la même chose que le français : rien d'ajouté, rien d'oublié, ni plus sûr, ni plus inquiétant.
- Garde chaque `{0}`, le même nombre de fois, et tous les nombres.
- Garde l'espace au début et à la fin d'un texte : il se colle à un autre.
- Phrases courtes, mots courants. Vouvoiement : `usted`, `Sie`, `você`. Pas de « tu » en espagnol ni en allemand.
- Un bouton cité garde son nom affiché exact. S'il est cité, cherche d'abord sa traduction.
- Un même mot se traduit pareil partout, sauf les mots à deux sens ci-dessous.
- « annulable » reste une promesse limitée : ne la remplace pas par « tout peut être annulé ».
- **Un nom de Windows** (page, bouton, service) : écris celui que Windows affiche dans cette langue. Deux sources : « Microsoft UI String Search », les textes des produits Microsoft (lien sur https://learn.microsoft.com/en-us/globalization/reference/microsoft-language-resources), ou un Windows installé dans cette langue. Une page d'aide en espagnol, en allemand ou en portugais ne suffit pas : elle est souvent traduite par une machine. **Ne recopie pas un nom de Windows que tu n'as pas pu confirmer** : décris la page avec des mots simples, et signale-le à la relecture. Une traduction déjà présente dans MAUS n'est pas une preuve.
- Ne se traduisent pas : MAUS, les noms de produits, les chemins, les clés de registre, les commandes, les identifiants (`M05.fast-startup`), XMP, EXPO, HDR, V-Sync, FCLK, WHEA.

## Écriture de chaque langue

| | en | es | de | pt-BR |
|---|---|---|---|---|
| Guillemets de « Ouvrir » | "Open" | «Abrir», sans espace | „Öffnen“ | “Abrir” |
| Espace avant `: ; ! ?` | non | non | non | non |
| `{0} %` | `{0}%`, sans espace | `{0} %` | `{0} %` | `{0} %` |
| Go, Mo, Ko, To | GB, MB, KB, TB | GB, MB, KB, TB | GB, MB, KB, TB | GB, MB, KB, TB |
| Virgule de 1,35 V | 1.35 V | 1,35 V | 1,35 V | 1,35 V |
| `(o/N)` | (y/N) | (s/N) | (j/N) | (s/N) |

- Go par seconde : GB/s. Gio : GiB.
- Allemand : `WLAN` pour le Wi-Fi (sauf une norme, « Wi-Fi 7 »), `Strg` pour Ctrl, `Esc` pour Échap. Les noms prennent une majuscule. Surveille la longueur : un bouton allemand est souvent un tiers plus long.
- Espagnol : `¿…?` et `¡…!`, avec les deux signes.
- Portugais : du Brésil (`tela`, `arquivo`, `você`), pas du Portugal (`ecrã`, `ficheiro`).
- « 0 » : singulier en portugais, comme en français ; pluriel en anglais, espagnol et allemand.
- Les mots que la commande `maus --set` accepte ne changent pas avec la langue : ils sont dans `src/Maus.Cli/PreferenceCommands.cs`.

## Mots à deux sens

| Français | Sens 1 | Sens 2 |
|---|---|---|
| Annuler | renoncer : Cancel, Cancelar, Abbrechen, Cancelar | défaire une correction : Undo, Deshacer, Rückgängig machen, Desfazer |
| Arrêter | un test : Stop, Detener, Stoppen, Parar | le PC : Shut down, Apagar, Herunterfahren, Desligar |
| Mémoire | la RAM : Memory, Memoria, **Arbeitsspeicher**, Memória | les disques, « Stockage » : Storage, Almacenamiento, **Speicher**, Armazenamento |
| Relevé | l'action de mesurer : Recording, Registro, Aufzeichnung, Gravação | le résultat gardé : regarde la phrase |
| Journal | celui des corrections : Fix journal, Registro de correcciones, Korrekturprotokoll, Registro de correções | celui de Windows, un fichier : Log, Registro, Protokoll, Log |
| Portable | l'ordinateur : Laptop, Portátil, Laptop, Notebook | un programme sans installation : portable |
| Faible | une gravité : minor, baja, niedrig, baixa | un gain : small, pequeño, gering, pequeno |
| Image | une photo : Image, Imagen, Bild, Imagem | dans un jeu : Frame, Imagen, Bild, Quadro |
| Session | « ouverture de session » de Windows : sign-in, inicio de sesión, Anmeldung, logon | une « séance » de corrections : fix session, sesión de correcciones, Korrektursitzung, sessão de correções |

## Termes de MAUS

| Français | en | es | de | pt-BR |
|---|---|---|---|---|
| Accueil | Home | Inicio | Startseite | Início |
| Atelier | Workshop | Taller | Werkstatt | Oficina |
| Constats | Findings | Hallazgos | Befunde | Constatações |
| Corrections | Fixes | Correcciones | Korrekturen | Correções |
| Historique | History | Historial | Verlauf | Histórico |
| Suivi | Follow-up | Seguimiento | Nachverfolgung | Acompanhamento |
| Mon PC | My PC | Mi PC | Mein PC | Meu PC |
| Mon matériel | My hardware | Mi hardware | Meine Hardware | Meu hardware |
| En direct | Live | En directo | Live | Ao vivo |
| Capteurs | Sensors | Sensores | Sensoren | Sensores |
| Processus | Processes | Procesos | Prozesse | Processos |
| Pilotes | Drivers | Controladores | Treiber | Drivers |
| Stockage | Storage | Almacenamiento | Speicher | Armazenamento |
| Tests | Tests | Pruebas | Tests | Testes |
| Fiche du PC | PC details | Ficha del PC | PC-Steckbrief | Ficha do PC |
| Tester mon PC | Test my PC | Probar mi PC | PC testen | Testar meu PC |
| Plus d'outils | More tools | Más herramientas | Weitere Werkzeuge | Mais ferramentas |
| À faire vous-même | To do yourself | Para hacer usted mismo | Selbst zu erledigen | Para fazer você mesmo |
| Réparer | Repair | Reparar | Reparieren | Reparar |
| Optimiser | Optimize | Optimizar | Optimieren | Otimizar |
| Paramètres | Settings | Configuración | Einstellungen | Configurações |
| Demander de l'aide | Ask for help | Pedir ayuda | Hilfe anfordern | Pedir ajuda |
| Lancer l'audit | Run the audit | Iniciar la auditoría | Audit starten | Iniciar a auditoria |
| Annuler cette correction | Undo this fix | Deshacer esta corrección | Diese Korrektur rückgängig machen | Desfazer esta correção |
| Annuler cette séance | Undo this session | Deshacer esta sesión | Diese Sitzung rückgängig machen | Desfazer esta sessão |
| Recommandé | Recommended | Recomendado | Empfohlen | Recomendado |
| Avancé | Advanced | Avanzado | Erweitert | Avançado |
| annulable | reversible | reversible | umkehrbar | reversível |
| Joueur | Gamer | Jugador | Gamer | Gamer |
| Confidentialité max | Maximum privacy | Privacidad máxima | Maximaler Datenschutz | Privacidade máxima |
| C'est voulu | It's intentional | Es intencionado | Das ist gewollt | É intencional |
| Signaler de nouveau | Report again | Volver a señalar | Wieder melden | Voltar a sinalizar |
| Mode technicien | Technician mode | Modo técnico | Technikermodus | Modo técnico |
| Mode limité | Limited mode | Modo limitado | Eingeschränkter Modus | Modo limitado |
| Droits administrateur | Administrator rights | Permisos de administrador | Administratorrechte | Permissões de administrador |
| Refermer les droits | Close administrator rights | Cerrar los permisos de administrador | Administratorrechte abgeben | Fechar as permissões de administrador |
| Constaté | Found | Detectado | Festgestellt | Encontrado |
| Attendu | Expected | Esperado | Erwartet | Esperado |
| Conforme | Compliant | Conforme | Konform | Conforme |
| Optimisation possible | Possible optimization | Optimización posible | Optimierung möglich | Otimização possível |
| À surveiller | To watch | A vigilar | Zu beobachten | A observar |
| Problème | Problem | Problema | Problem | Problema |
| Indéterminé | Undetermined | Indeterminado | Unbestimmt | Indeterminado |
| Gravité | Severity | Gravedad | Schweregrad | Gravidade |
| critique | critical | crítica | kritisch | crítica |
| importante | serious | importante | hoch | alta |
| moyenne | moderate | media | mittel | média |
| faible | minor | baja | niedrig | baixa |
| Pourquoi ce score ? | Why this score? | ¿Por qué esta puntuación? | Warum diese Punktzahl? | Por que esta pontuação? |
| Sécurité | Security | Seguridad | Sicherheit | Segurança |
| activé | on | activado | aktiviert | ativado |
| désactivé | off | desactivado | deaktiviert | desativado |
| réglage de Windows par défaut | Windows default setting | ajuste predeterminado de Windows | Windows-Standardeinstellung | configuração padrão do Windows |
| Processeur | Processor | Procesador | Prozessor | Processador |
| Carte graphique | Graphics card | Tarjeta gráfica | Grafikkarte | Placa de vídeo |
| Carte mère | Motherboard | Placa base | Mainboard | Placa-mãe |
| Mémoire vive | Memory (RAM) | Memoria RAM | Arbeitsspeicher | Memória RAM |
| Pilote graphique | Graphics driver | Controlador gráfico | Grafiktreiber | Driver de vídeo |
| Écran bleu | Blue screen | Pantalla azul | Bluescreen | Tela azul |
| Démarrage rapide de Windows | Windows fast startup | Inicio rápido de Windows | Schnellstart von Windows | Inicialização rápida do Windows |
| Mode Jeu | Game Mode | Modo de juego | Spielmodus | Modo de Jogo |
| Barre des tâches | Taskbar | Barra de tareas | Taskleiste | Barra de tarefas |
| Autonomie et silence | Battery life and quiet operation | Autonomía y silencio | Akkulaufzeit und Ruhe | Autonomia e silêncio |
| Images par seconde | Frames per second | Imágenes por segundo | Bilder pro Sekunde | Quadros por segundo |
| Redémarrage en attente | Restart pending | Reinicio pendiente | Neustart ausstehend | Reinicialização pendente |
| Mettre à jour et redémarrer (menu de Windows) | Update and restart | Actualizar y reiniciar | Aktualisieren und neu starten | Atualizar e reiniciar |
| Journal des corrections | Fix journal | Registro de correcciones | Korrekturprotokoll | Registro de correções |
| Carnet de santé du PC | PC health log | Registro de salud del PC | Gesundheitsprotokoll des PCs | Caderneta de saúde do PC |
| Clé USB : vraie capacité | USB stick: real capacity | Memoria USB: capacidad real | USB-Stick: echte Kapazität | Pendrive: capacidade real |
| Vérifier mon installation | Check my installation | Comprobar mi instalación | Meine Installation prüfen | Verificar minha instalação |
| moteur (de MAUS) | engine | motor | Engine | mecanismo |
| barrette de mémoire | memory stick | módulo de memoria | Speichermodul | módulo de memória |
| point de restauration | restore point | punto de restauración | Wiederherstellungspunkt | ponto de restauração |
| stratégie (de Windows) | policy | directiva | Richtlinie | política |
| tâche planifiée | scheduled task | tarea programada | geplante Aufgabe | tarefa agendada |

## Relecture

Deux passages, par deux lecteurs différents : celui qui corrige ne valide pas ses propres corrections.

1. **Sortir les textes à relire.** `<étiquette>` est la dernière version publiée (`git tag`) :
   `git show <étiquette>:src/Maus.Core/Localization/i18n/en.json > ../ancien-en.json`
   À relire : les clés nouvelles, et les traductions changées sous une même clé.
2. **Premier lecteur** : compare chaque texte au français. Sens exact ? Rien d'ajouté ni d'oublié ? Accords justes ? Mot de Windows confirmé ? Même mot que le tableau ? Il rend la clé française exacte et sa correction.
3. **Second lecteur** : vérifie chaque correction. Il refuse une simple préférence : on ne change que ce qui est faux, ambigu ou maladroit.
4. **Textes « Constaté »** : une traduction changée fait sauter des marques « voulu ». Suis d'abord [changer-un-texte.md](changer-un-texte.md), « Changer un texte Constaté ».
5. `merge`, les essais, puis le contrôle complet (`tools/verifier.ps1`).
6. Une langue jamais relue par une personne qui la parle se dit telle. Ne l'annonce pas « vérifiée ».
