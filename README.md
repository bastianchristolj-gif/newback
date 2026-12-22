# newback

Un menu Démarrer **et** un centre de contrôle de remplacement pour Windows 10 / 11.
L'appli est légère, moderne, gratuite et utilise un effet verre.

![Barre des tâches](docs/barre.png)

<table>
  <tr>
    <td rowspan="2"><img src="docs/demarrer.png" alt="Menu Démarrer" width="430"></td>
    <td><img src="docs/centre.png" alt="Centre de contrôle" width="300"></td>
  </tr>
  <tr>
    <td><img src="docs/arriere-plan.png" alt="Applis en arrière-plan" width="268"></td>
  </tr>
</table>

### Dynamic Island

<p><img src="docs/ile.png" alt="Île fermée"></p>
<p><img src="docs/ile-lecteur.png" alt="Île ouverte sur le lecteur"></p>
<p><img src="docs/ile-fonds.png" alt="Île ouverte sur les fonds d'écran"></p>

### Lecteur de musique

<p><img src="docs/lecteur.png" alt="Lecteur de musique"></p>

## Installer

1. Téléchargez **newback-Setup.exe** dans les *Releases* de cette page, puis lancez-le.
2. Si Windows affiche un avertissement, c'est que le programme n'est pas signé : « Informations complémentaires », puis « Exécuter quand même ».

`Ctrl + Alt + B` ramène la barre de Windows à tout moment. Pour désinstaller : Paramètres Windows → Applications → newback.

## Fonctions

### Menu Démarrer (touche Windows ou bouton Démarrer)
- Message d'accueil (« Bonjour, … ») et date.
- **Recherche instantanée** : sans accents, par début de mot ou par initiales (`vsc` → Visual Studio Code).
  - `↑ ↓` pour choisir, `Entrée` pour lancer, `Ctrl + Maj + Entrée` pour lancer en administrateur.
  - Sans résultat, `Entrée` exécute la commande tapée (`cmd`, `notepad fichier.txt`, `C:\`…).
- **Épinglées** : grille de tuiles. Clic droit pour épingler, désépingler, déplacer, lancer en admin, ouvrir l'emplacement ou désinstaller.
- **Recommandées** : fichiers récents, puis applis souvent utilisées, puis applis récemment installées.
- **Toutes les applications** : liste de A à Z. Un clic sur une lettre ouvre la grille alphabétique.
- **En verre** : recherche, épinglées, recommandées et pied du menu sont des cartes de verre. Sur un petit écran, le menu montre moins de rangées au lieu de couper.
- **Pied du menu** :
  - photo et nom du compte ;
  - raccourcis Documents, Téléchargements, Images, Explorateur et Paramètres ;
  - bouton Marche/Arrêt.

### Centre de contrôle (`Win + A` ou icône réseau/son de la barre des tâches)
- **Lecteur multimédia** :
  - pochette (et la même pochette floutée en fond), titre, artiste, icône et nom de l'appli ;
  - **barre de progression en vague animée** : la partie lue ondule pendant la lecture et s'aplatit à la pause ;
    on clique ou on glisse dessus pour avancer ou reculer ;
  - fond teinté de la couleur dominante de la pochette ;
  - précédent, lecture/pause et suivant (avec les touches multimédia en secours si l'appli ignore la commande) ;
  - **flèches ‹ › pour passer d'un lecteur à l'autre** quand plusieurs jouent (Spotify, navigateur…).
  - le lecteur disparaît quand rien ne joue.
- **Tuiles** : réseau, Wi-Fi, Bluetooth, mode sombre, batterie. Seules celles que le PC possède sont affichées
  (pas de Wi-Fi « Indisponible » sur un PC fixe).
- **Curseurs** : luminosité (écran de portable) et son ; un clic sur le haut-parleur coupe le son.
- **Actions** : capture d'écran, projeter, paramètres de Windows, paramètres de newback.
- **Verre** : la teinte s'épaissit toute seule quand le fond est trop clair (ou trop sombre) pour le texte.

### Ouverture / fermeture (même logique pour les deux panneaux, dans `Views/GlassPanel.cs`)
- Le même raccourci ou le même clic ouvre le panneau s'il est fermé, et le ferme s'il est ouvert.
- Il se ferme aussi par un clic à l'extérieur, une perte de focus ou Échap.
- Un appui pendant le fondu de fermeture le rouvre aussitôt.
- Un seul panneau à la fois : ouvrir l'un cache l'autre instantanément, avant la capture de l'effet verre.
- Une fermeture ne peut jamais rester bloquée : une minuterie de sécurité termine la fermeture si l'animation ne le signale pas.

### Seuls les menus newback s'ouvrent
- La touche Windows, `Ctrl + Échap`, le bouton Démarrer, `Win + A` et l'icône réseau/son sont interceptés.
- **Filet de sécurité** : si le menu Démarrer ou les paramètres rapides de Windows apparaissent quand même,
  newback les referme aussitôt et ouvre les siens à la place.

### Barre des tâches newback
La barre de Windows est cachée tant que newback tourne. Elle est réaffichée à la fermeture ou si on désactive l'option.
- **Centre** :
  - bouton Démarrer newback ;
  - applis épinglées (reprises de votre barre Windows au premier lancement) et fenêtres ouvertes, regroupées par appli ;
  - indicateur sous les applis ouvertes, qui s'allonge et prend la couleur d'accent pour l'appli au premier plan.
  - Clic : ouvrir ou ramener l'appli, la réduire si elle est déjà devant, passer à la fenêtre suivante s'il y en a plusieurs.
  - Clic molette : nouvelle fenêtre.
  - Clic droit : liste des fenêtres, nouvelle fenêtre, épingler/détacher, déplacer, fermer.
  - Glisser une icône à la souris pour la déplacer n'importe où dans la barre.
- **Lecture en cours (gauche)** : pochette, titre, lecture/pause ; un clic ouvre juste au-dessus une fenêtre vitrée
  avec le lecteur complet (grande pochette, vague de progression, commandes, changement de lecteur) et le volume.
- **Zone système (droite)** :
  - `^` ouvre la fenêtre newback des **applis en arrière-plan**. Les icônes de la zone de notification
    (Discord, Spotify…) sont lues dans le registre de Windows. Un clic ouvre l'appli ; au clic droit, l'option
    « Options de l'icône (Windows) » donne accès aux menus propres à chaque appli ;
  - réseau, son et batterie ouvrent le centre de contrôle ;
  - l'horloge ouvre la fenêtre newback **horloge et calendrier** : grande horloge, calendrier du mois,
    minuteur « Concentration » (le temps restant s'affiche sous l'heure dans la barre) et un bouton vers
    les notifications de Windows (une appli ne peut pas les lire elle-même) ;
  - les **notifications de newback** (fin de concentration) sont une bulle de verre au-dessus de la barre. Elle ne prend pas le focus,
    attend si la souris est dessus et part au bout de 6 secondes. En plein écran, c'est la bulle de Windows qui sert ;
  - le bord droit affiche le bureau.
- **Plusieurs écrans** : une barre par écran, avec le fond d'écran de chacun. Les menus s'ouvrent sur l'écran où l'on clique
  (au clavier : l'écran principal). Désactivable.
- **Réglages** : opacité, taille des icônes, applis au centre ou à gauche, dessin du bouton Démarrer, secondes.
- Trop d'applis pour la largeur : le lecteur se cache, puis la liste défile à la molette. Molette sur l'icône du son : volume.
- **Ctrl + Alt + B** : revenir à la barre de Windows, ou reprendre celle de newback.
- **Gardien** : un second petit processus newback remet la barre de Windows si newback est fermé de force, et le relance s'il a planté.
- **Fond** : bande floutée de votre fond d'écran avec une teinte. La barre se cache en plein écran (jeux, vidéos).
- **Barre flottante** : 75 % de la largeur par défaut, centrée, coins arrondis (réglable de 50 à 100 %).

### Apparence
- **Effet verre** : juste avant l'ouverture, newback capture ce qu'il y a derrière, puis le floute et le teinte.
  Il marche même si la transparence de Windows est coupée.
- Toutes les animations passent par `Motion` : ressorts qu'on peut couper en route sans saut. Elles suivent le réglage « Animations » de newback, pas celui de Windows.
- **Un seul thème** : le rouge newback, en clair ou en sombre (Auto suit Windows).
- **Aperçus, menus du clic droit et info-bulles en verre** : l'écran derrière est photographié une seule fois à l'ouverture, puis l'image est libérée à la fermeture.
- **Barre et réglages en verre** : le fond d'écran flouté, une teinte, de la lumière en haut et un liseré. Dessiné par newback, donc visible même si la transparence de Windows est coupée.
- **Windows Terminal** (Paramètres → Apparence) : un clic lui donne le style newback (verre sombre, rouge newback,
  Cascadia Code, onglets Mica) ; ses réglages d'origine sont sauvegardés et restaurables.

### Menu du bureau (clic droit)
- À un endroit vide du bureau : menu newback en verre — Affichage (taille des icônes, afficher/masquer), Actualiser,
  Copier, Coller, Annuler, Ouvrir dans le Terminal, Nouveau (dossier, document texte, script .bat,
  script .ps1), Paramètres d'affichage, Personnaliser. Sur une icône (ou une sélection) : Ouvrir,
  Exécuter en tant qu'administrateur, Ouvrir l'emplacement du fichier, Couper, Copier, Copier le chemin d'accès,
  Créer un raccourci, Renommer, Supprimer, Propriétés. Maj + clic droit : le menu de Windows. Désactivable (Comportement).

### Aperçus des fenêtres (barre des tâches)
- Au survol d'une appli ouverte : son nom, le nombre de fenêtres et une **miniature en direct** de chaque fenêtre
  (dessinée par Windows). Clic sur une miniature = cette fenêtre au premier plan ; ✕ pour la fermer.

### Dynamic Island (en haut de l'écran)
- **Accrochée au bord de l'écran**, avec les coins du haut inversés et ceux du bas arrondis.
- **Fermée** : l'heure ; pendant la lecture, la pochette et un petit égaliseur animé.
- **Au clic** (jamais au survol) : le lecteur — pochette (ou miniature de la vidéo) à gauche ; à droite le titre, l'artiste,
  la pastille de l'appli, une vague épaisse et les commandes (aléatoire, précédent, lecture, suivant, répéter).
  Vague, pastille, bouton lecture et lueur de fond prennent la couleur de la miniature (rouge sinon). Flèches ‹ › s'il y a plusieurs lecteurs.
- **Verre** : ce qu'il y a derrière l'île est flouté, coloré et teinté (plus sombre sur un fond clair), avec un bord éclairé et une ombre.
- **Toujours au milieu** : si Windows déplace la fenêtre (écran éteint, rebranché, autre résolution), l'île se recentre toute seule.
- **Points** en bas de l'île ouverte : un point = une interface. Clic sur un point (ou molette) pour changer.
- **Fonds d'écran** (2e point) : les images du dossier `wallpaper` du Bureau (ou d'un autre dossier, via la puce)
  en vignettes ; un clic change le fond d'écran de Windows.
  Le fond choisi est entouré. Molette = défilement doux des vignettes.
- Elle reste ouverte jusqu'à un clic ailleurs (ou un nouveau clic sur l'île).
- Cachée en plein écran ; désactivable dans Paramètres → Barre des tâches.

### Menu rapide (clic droit sur Démarrer, Win + X)
- Outils système (applications, alimentation, gestionnaires, disques, observateur d'événements, terminal normal ou administrateur).
- Accès rapide (explorateur, recherche, Exécuter, bureau) et rangée Verrouiller / Déconnexion / Veille / Redémarrer / Arrêter.

### Léger
- Seuls la barre et le menu Démarrer sont prêts au lancement ; les autres panneaux sont créés au premier clic.
- Le fond de la barre est une petite bande du fond d'écran, floutée une seule fois (aucun effet permanent).
- La liste des applis n'est refaite que si une fenêtre change ; tout est en pause quand la barre est cachée (plein écran).
- La mémoire est nettoyée après la fermeture d'un panneau, et toutes les 10 minutes seulement si elle a grossi.
- Musique, fenêtres, plein écran : Windows prévient newback, qui ne vérifie lui-même que de loin en loin.
- Le verre de la barre et des réglages est une petite image fixe, calculée une fois ; l'île n'est refaite que quand la fenêtre derrière elle change.
- L'horloge de la barre ne se réveille qu'une fois par minute (chaque seconde seulement pendant une session de concentration).
- Le type de réseau n'est recalculé que quand Windows signale un changement.
- Le trait de l'appli active suit Windows directement, sans interrogation régulière.

## Compiler

1. Installez le **SDK .NET 11** : <https://dotnet.microsoft.com/download/dotnet/11.0>
2. Double-cliquez sur `build.bat`. Il produit :
   - `publish\newback.exe` : l'appli seule ;
   - `setup\newback-V1-Setup.exe` : l'installateur (projet `installer/Setup.csproj`).
3. Lancez `setup\newback-V1-Setup.exe` pour installer, ou directement `publish\newback.exe`.

L'installateur :
- installe newback pour l'utilisateur courant (sans droits administrateur), avec un raccourci dans le menu Démarrer ;
- propose le lancement au démarrage de Windows et une icône sur le Bureau ;
- installe « .NET 11 Desktop Runtime » avec winget s'il manque, et n'en parle pas s'il est déjà là ;
- met à jour les versions installées avec l'ancien installateur (Inno Setup) ;
- ferme proprement newback avant une mise à jour ou une désinstallation (la barre de Windows revient).

L'exe publié est petit (il utilise le runtime .NET 11 installé). Pour un exe qui tourne sans rien installer,
remplacez `--self-contained false` par `--self-contained true` dans `build.bat` (fichier beaucoup plus gros).

### Tests

`dotnet run --project tests/newback.Tests.csproj` vérifie la logique (clavier, icônes, réglages, plusieurs écrans…)
sans toucher à la vraie barre ni aux vrais réglages. Ajouter `images` dessine la barre et les paramètres dans des fichiers PNG.
`dotnet run --project tests-setup/newback.SetupTests.csproj` fait de même pour l'installateur (compiler avec `build.bat` avant).

## Paramètres

Il y a deux façons d'ouvrir la fenêtre **Paramètres** :
- dans le menu, bouton Marche/Arrêt puis « Paramètres de newback » ;
- par l'icône de la zone de notification.

La fenêtre est en verre sombre, avec une barre latérale et une page d'accueil (salutation, astuce, tuiles).
Pages :
- **Comportement** : touche Windows, bouton Démarrer, centre de contrôle, lancement avec Windows ;
- **Apparence** : mode clair / sombre, animations, effet verre, intensité du flou, position du menu, recommandations, message d'accueil, Windows Terminal ;
- **Barre des tâches** : barre newback, largeur, lecteur de musique, Dynamic Island ;
- **Épinglées** : ordre des applis épinglées, et bouton « Ajouter des applications » (liste avec recherche) ;
- **Maintenance** : recharger les applis, effacer l'historique, réapprendre l'icône réseau, dossier des réglages ;
- **À propos**.

Tout est enregistré dans `%AppData%\newback\settings.json`.

## Organisation du projet

```
newback/
├─ newback.sln / newback.csproj / app.manifest
├─ App.xaml(.cs)            Démarrage, icône de notification, liens entre les fenêtres
├─ Assets/                  Logo (newback.ico pour le .exe, Logo.png pour les fenêtres)
├─ build.bat                Compilation en un seul .exe + création du setup
├─ Directory.Build.props    Numéro de version (appli et setup)
├─ installer/               L'installateur : fenêtre, copie des fichiers, détection de .NET
├─ tests/ et tests-setup/   Tests de l'appli et de l'installateur
├─ Core/                    Cœur technique
│  ├─ InputHooks.cs         Touche Windows, Win + A, clics sur la barre des tâches
│  ├─ Native.cs             Fonctions Windows (Win32)
│  ├─ Glass.cs              Effet verre (capture + flou)
│  ├─ WallpaperGlass.cs     Verre de la barre et des réglages (fond d'écran)
│  ├─ IslandGlass.cs        Verre de la Dynamic Island
│  ├─ Motion.cs             Moteur de toutes les animations
│  ├─ MemoryTrimmer.cs      Nettoyage mémoire et flou logiciel du fond de la barre
│  ├─ Theme.cs              Couleurs clair/sombre et accent rouge
│  ├─ AppSettings.cs        Réglages (JSON)
│  ├─ NativeTaskbar.cs      Cacher / réafficher la barre de Windows
│  ├─ SystemPaths.cs        Chemins complets des programmes de Windows (sécurité)
│  ├─ WinApi.cs             Fonctions Windows pour la barre des tâches
│  └─ TrayIcon.cs           Icône de la zone de notification
├─ Data/                    Données affichées
│  ├─ AppCatalog.cs         Liste des applis et icônes
│  ├─ RecentFiles.cs        Fichiers récents
│  └─ UserInfo.cs           Nom et photo du compte
├─ Services/                Contrôle du système
│  ├─ AudioService.cs       Volume / sourdine
│  ├─ BrightnessService.cs  Luminosité
│  ├─ MediaService.cs       Lecture en cours
│  ├─ SystemToggles.cs      Wi-Fi, Bluetooth, mode sombre, batterie
│  ├─ WindowService.cs      Fenêtres ouvertes (liste, activer, réduire, fermer)
│  ├─ TrayIconsService.cs   Icônes de la zone de notification (registre de Windows)
│  ├─ FocusTimer.cs         Minuteur « Concentration »
│  ├─ TaskbarPins.cs        Applis épinglées à la barre
├─ Styles/                  Apparence
│  ├─ Colors.xaml           Couleurs par défaut
│  └─ Controls.xaml         Boutons, tuiles, interrupteurs, curseurs…
└─ Views/                   Fenêtres
   ├─ GlassPanel.cs         Base commune : effet verre, animations, ouverture/fermeture
   ├─ WaveProgress.cs       Barre de progression en vague animée
   ├─ MediaPlayerCard       Lecteur multimédia (partagé : centre de contrôle + widget)
   ├─ MediaFlyoutWindow     Fenêtre du widget « Lecture en cours »
   ├─ GlassBack.cs           Verre des menus du clic droit, info-bulles et étiquettes
   ├─ ToastWindow            Notification de newback, en verre
   ├─ TrayFlyoutWindow      Fenêtre des applis en arrière-plan (flèche ^)
   ├─ PowerMenuWindow       Menu rapide : clic droit sur Démarrer ou Win + X
   ├─ DesktopMenuWindow     Menu du clic droit sur le bureau
   ├─ IslandWindow          Dynamic Island (heure, lecteur, fonds d'écran)
   ├─ WindowPreview.cs      Aperçus des fenêtres au survol de la barre
   ├─ ClockFlyoutWindow     Horloge, calendrier et minuteur « Concentration »
   ├─ TaskbarWindow         Barre des tâches newback
   ├─ MainWindow            Menu Démarrer
   ├─ ControlCenterWindow   Centre de contrôle
   └─ SettingsWindow        Paramètres
```

## Sécurité

- Tourne **sans droits administrateur** (`asInvoker`), installation pour l'utilisateur courant.
- Les programmes de Windows (shutdown, explorer, taskmgr, PowerShell…) sont lancés par leur **chemin complet**,
  et les DLL de Windows ne sont cherchées que dans System32 : impossible de les remplacer par un faux fichier
  placé à côté de newback.
- Le crochet clavier ne fait que repérer la touche Windows, Win + A, Win + X et Ctrl + Échap :
  **aucune frappe n'est enregistrée** (le journal `debug.log` ne note que des clics sur la barre des tâches).
- Réseau : newback n'envoie rien et ne se connecte à aucun site.
- Aucune télémétrie, aucun compte.

## Diagnostic

Si l'icône réseau/son ouvre encore le panneau de Windows, regardez `%AppData%\newback\debug.log` :
il indique quel élément de la barre des tâches a été cliqué et ce que newback a appris.

## Limites de la barre des tâches

- Le bouton `^` liste les applis en arrière-plan (d'après le registre de Windows) : clic pour les ouvrir,
  clic droit pour les fermer. Les menus propres à chaque icône (clic droit de Discord, etc.) ne sont pas accessibles.
- Les barres des autres écrans n'ont ni lecteur ni flèche `^` ; elles n'existent que si Windows y affiche la sienne
  (Paramètres Windows → Personnalisation → Barre des tâches → « Afficher sur tous les écrans »).

## Limites

- newback **ne modifie pas Explorer**. Il intercepte la touche Windows, `Win + A` et les clics sur la barre des tâches,
  puis affiche ses propres fenêtres. Quand on le quitte, Windows redevient normal.
- Quand une fenêtre **lancée en administrateur** est au premier plan, Windows bloque l'interception du clavier.
  Ce sont alors les menus de Windows qui s'ouvrent.
- La luminosité ne se règle que sur un écran intégré (portable). Les écrans externes ne la gèrent généralement pas.
- L'économiseur d'énergie n'a pas d'API publique : la tuile Batterie ouvre la page de paramètres correspondante.

## Conditions d'utilisation

Voir [installer/LICENCE.txt](installer/LICENCE.txt).
