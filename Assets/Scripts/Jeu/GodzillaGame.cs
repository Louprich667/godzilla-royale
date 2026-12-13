using System.Collections.Generic;
using UnityEngine;

/// GODZILLA ROYALE — gestion de la partie.
///
/// RÈGLES
///  - L'IA part d'un point A tiré au hasard dans les rues (assez loin de l'ISIB) et veut
///    rejoindre l'ISIB (point B) par le plus court chemin (A*).
///  - Tour par tour : l'IA avance pendant 10 s, puis le joueur a 10 s pour placer Godzilla.
///  - Godzilla bloque les rues dans un cercle autour de lui. Quand il se déplace, il laisse
///    des DÉCOMBRES qui restent bloqués (option leaveRubble) : on peut ainsi encercler l'IA.
///  - Au début de chaque tour de l'IA, son chemin est recalculé avec les rues bloquées.
///    Plus aucun chemin -> VICTOIRE. L'IA atteint l'ISIB -> DÉFAITE.
///
/// TOUCHES (après un clic dans la fenêtre Game)
///  Espace : commencer la partie / terminer son tour plus tôt
///  Clic   : placer Godzilla (pendant ton tour)
///  N      : nouvelle partie        G : afficher la grille des rues (contrôle)
///  I      : placer l'ISIB à la souris (enregistré)
///  F      : mode test (le cercle suit la pièce partout, traces vertes / orange)
///  F1 / F2: aperçu de l'incendie / des confettis de fin de partie (avant ou après une partie)
///  H      : afficher / cacher le tracé jaune du chemin de l'IA
///  O      : tableau des réglages (durées des tours, vitesse de l'IA, détection...)
///  Le jeu se met en pause pendant le mode calibration (touche Y).
///
/// INSTALLATION : rien à faire. Si aucun objet GodzillaGame n'est dans la scène, il est créé
/// automatiquement au lancement. Pour régler les paramètres dans l'Inspector de façon durable :
/// GameObject > Create Empty, nommé "Godzilla Royale", puis Add Component > GodzillaGame.
public class GodzillaGame : MonoBehaviour
{
    [Header("ISIB (point B)")]
    [Tooltip("Position de l'ISIB sur la carte. Remplacée par la sauvegarde si tu l'as placée avec la touche I.")]
    public Vector3 isibPosition = new Vector3(0.25f, 0f, 3.7f);
    public KeyCode placeIsibKey = KeyCode.I;

    [Header("Tours")]
    [Tooltip("Durée du tour de l'IA (secondes)")]
    public float turnSeconds = 10f;
    [Tooltip("Durée du tour du joueur (secondes)")]
    public float playerTurnSeconds = 10f;
    [Tooltip("Vitesse de l'IA (unités Unity par seconde). La carte fait ~3,9 unités de long.")]
    public float aiSpeed = 0.08f;

    [Header("Godzilla")]
    [Tooltip("Rayon de la zone bloquée (unités Unity). 0.06 ≈ 1,5 cm sur la maquette.")]
    public float godzillaRadius = 0.06f;
    [Tooltip("Godzilla laisse des décombres bloquants quand il se déplace")]
    public bool leaveRubble = true;

    [Header("Départ de l'IA")]
    [Tooltip("Distance minimale (à vol d'oiseau) entre le départ de l'IA et l'ISIB")]
    public float minStartDistance = 1.8f;

    [Header("Chrono de partie")]
    [Tooltip("Partie limitée dans le temps (chrono affiché dans le parc)")]
    public bool useGameClock = true;
    [Tooltip("Durée de la partie (minutes)")]
    public float gameClockMinutes = 3f;
    [Tooltip("Vie de la ville : verdure, lapins, voitures, eau (décoratif)")]
    public bool cityLifeOn = true;
    [Tooltip("À la fin du chrono : vrai = Godzilla gagne (il a tenu), faux = l'IA gagne")]
    public bool clockTimeoutPlayerWins = true;
    [Tooltip("Hauteur des chiffres du chrono (unités carte, 0.09 ≈ 2 cm)")]
    public float clockTextSize = 0.09f;

    [Header("Carte")]
    [Tooltip("Couleur du parc (matériau « Parc » de la maquette 3D). Alpha à 0 = couleur d'origine")]
    public Color parkColor = new Color(0.25f, 0.65f, 0.25f, 1f);

    [Header("Touches")]
    public KeyCode startKey = KeyCode.Space;
    public KeyCode newGameKey = KeyCode.N;
    public KeyCode gridDebugKey = KeyCode.G;
    [Tooltip("Mode test : le cercle suit la pièce partout, sans règles, et laisse des traces")]
    public KeyCode testModeKey = KeyCode.F;
    [Tooltip("Aperçu de l'incendie de fin de partie (hors tour de jeu)")]
    public KeyCode previewFireKey = KeyCode.F1;
    [Tooltip("Aperçu des confettis de fin de partie (hors tour de jeu)")]
    public KeyCode previewConfettiKey = KeyCode.F2;
    [Tooltip("Afficher le tracé jaune du chemin de l'IA (caché = plus difficile)")]
    public bool showAIPath = true;
    [Tooltip("Affiche / cache le tracé jaune du chemin de l'IA")]
    public KeyCode pathToggleKey = KeyCode.H;
    [Tooltip("Ouvre / ferme le tableau des réglages (pendant le Play)")]
    public KeyCode settingsKey = KeyCode.O;

    // --- Mode test ---
    // Le jeu est mis de côté : le cercle rouge suit la pièce en continu. On laisse des points
    // VERTS là où la pièce est vue, et un point ORANGE là où elle a été perdue : en promenant
    // Godzilla sur toute la maquette, on voit d'un coup d'œil les zones mortes de la webcam.
    bool testMode;
    bool testSeen;
    Vector3 lastTrail = new Vector3(999f, 0f, 999f);
    readonly List<GameObject> testTraces = new List<GameObject>();

    enum State { Error, Ready, AITurn, PlayerTurn, Won, Lost }
    State state = State.Error;

    StreetGrid grid;
    EscapeAI ai;
    GodzillaBlocker godzilla;
    GodzillaDetector detector;
    GameRecorder recorder;
    GameSettingsPanel settings;
    GameVoice voice;
    GameEffects effects;
    GameMusic music;
    CityLife life;
    public CityLife Life => life;
    public bool GodzillaPlaced => godzilla != null && godzilla.IsPlaced;
    public Vector3 GodzillaPosition => godzilla.Position;
    public GameMusic Music => music;
    TextMesh clockText;
    float clockLeft;
    Vector3? parkCenter;
    public GameVoice Voice => voice;
    float pathAtPlayerTurnStart = -1f; // longueur du chemin de l'IA au début du tour du joueur
    ProjectionCalibrator calibrator;
    Camera cam;
    GameObject isibMarker;
    LineRenderer isibRing;

    readonly List<Vector3> rubble = new List<Vector3>();
    readonly List<GameObject> rubbleVisuals = new List<GameObject>();
    int goalCell = -1;
    float timer;
    bool placingIsib;
    bool aiTrapped;

    // Statistiques pour l'enregistrement de la partie
    int aiTurn;              // numéro du tour de l'IA
    int refusedThisTurn;     // placements refusés pendant le tour du joueur
    string placedBy = "";    // "webcam" ou "souris"
    float startPathLength;   // longueur du chemin au départ (sans blocage)
    // Détection webcam pendant le tour du joueur
    int detFrames, detSeenFrames, detLosses, detLossShots;
    long detBlobSum;
    bool detWasSeen;
    float detLostAt;
    string message = "";
    float messageUntil;
    GUIStyle barStyle, msgStyle;

    const string IsibKey = "GodzillaRoyale_isib";

    // Crée le jeu automatiquement s'il n'est pas déjà dans la scène.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoCreate()
    {
        if (FindObjectOfType<GodzillaGame>() != null) return;
        new GameObject("Godzilla Royale").AddComponent<GodzillaGame>();
    }

    void Start()
    {
        calibrator = FindObjectOfType<ProjectionCalibrator>();
        cam = calibrator != null ? calibrator.GetComponent<Camera>() : Camera.main;
        // Fond NOIR effacé à chaque image : avec la calibration (homographie) le ciel ne couvre pas tout
        // l'écran, et les animations (confettis, flammes) laissaient des traînées autour de la carte,
        // vues par la webcam -> fausses détections. Noir = rien n'est projeté hors de la maquette.
        if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; }
        TintPark();

        grid = GetComponent<StreetGrid>();
        if (grid == null) grid = gameObject.AddComponent<StreetGrid>();
        if (!grid.Build())
        {
            state = State.Error;
            ShowMessage("Grille des rues impossible à construire : voir la Console.", 30f);
            return;
        }

        if (PlayerPrefs.HasKey(IsibKey + "_x"))
            isibPosition = new Vector3(PlayerPrefs.GetFloat(IsibKey + "_x"), 0f, PlayerPrefs.GetFloat(IsibKey + "_z"));

        // Objets du jeu
        isibMarker = GameVisuals.MakeDisc("ISIB", transform, 0.035f, new Color(0f, 1f, 0.2f, 0.9f), 3006);
        isibRing = GameVisuals.MakeLine("Contour ISIB", transform, 0.008f, new Color(0f, 1f, 0.2f, 1f), 3007);

        var aiGo = new GameObject("IA");
        aiGo.transform.SetParent(transform, false);
        ai = aiGo.AddComponent<EscapeAI>();
        ai.speed = aiSpeed;
        ai.Init(grid, new Color(1f, 0.85f, 0f, 1f));

        var gzGo = new GameObject("Godzilla");
        gzGo.transform.SetParent(transform, false);
        godzilla = gzGo.AddComponent<GodzillaBlocker>();
        godzilla.Init(godzillaRadius);

        // Détection de la pièce physique par la webcam (la souris reste utilisable en secours)
        detector = GetComponent<GodzillaDetector>();
        if (detector == null) detector = gameObject.AddComponent<GodzillaDetector>();

        // Enregistrement des parties (journal + captures) pour régler l'équilibrage
        recorder = GetComponent<GameRecorder>();
        if (recorder == null) recorder = gameObject.AddComponent<GameRecorder>();
        recorder.detector = detector;

        // Effets de fin de partie (incendie / confettis)
        effects = GetComponent<GameEffects>();
        if (effects == null) effects = gameObject.AddComponent<GameEffects>();

        // Annonces vocales (fichiers dans Assets/Resources/Voix)
        voice = GetComponent<GameVoice>();
        if (voice == null) voice = gameObject.AddComponent<GameVoice>();

        // Musique rétro + bruitages (fichiers dans Assets/Resources/Sons)
        music = GetComponent<GameMusic>();
        if (music == null) music = gameObject.AddComponent<GameMusic>();
        music.Init(voice);

        // Tableau des réglages (touche O) : recharge aussi les réglages enregistrés
        settings = GetComponent<GameSettingsPanel>();
        if (settings == null) settings = gameObject.AddComponent<GameSettingsPanel>();
        settings.Init(this, detector);

        // Vie de la ville (verdure, lapins, voitures, eau) : décoratif, désactivable dans O
        life = GetComponent<CityLife>();
        if (life == null) life = gameObject.AddComponent<CityLife>();
        life.lifeOn = cityLifeOn;
        life.Init(grid, this);

        SetIsib(isibPosition, false);
        MakeClockText();
        NewGame();
    }

    // -------------------------------------------------------------------------------------
    // Boucle de jeu
    // -------------------------------------------------------------------------------------

    void Update()
    {
        if (state == State.Error) return;
        if (calibrator != null && calibrator.IsCalibrating) return; // pause pendant la calibration
        if (detector != null && detector.IsBusy) return;            // pause pendant la vue webcam (V)
        if (Input.GetKeyDown(settingsKey)) settings.Toggle();
        if (settings.IsOpen) return;                                // pause pendant les réglages (O)

        // Chrono de partie : tourne pendant les tours (pas en pause, pas avant Espace)
        if (useGameClock && (state == State.AITurn || state == State.PlayerTurn) && !testMode)
        {
            clockLeft -= Time.deltaTime;
            if (clockLeft <= 0f) { clockLeft = 0f; EndByClock(); }
        }
        music.SetTension(useGameClock && (state == State.AITurn || state == State.PlayerTurn) ? clockLeft : 999f);
        UpdateClockText();

        // Petit effet de pulsation sur l'ISIB
        float s = 1f + 0.15f * Mathf.Sin(Time.time * 4f);
        isibMarker.transform.localScale = new Vector3(s, 1f, s);

        if (Input.GetKeyDown(testModeKey)) { SetTestMode(!testMode); return; }
        if (testMode) { UpdateTestMode(); return; }

        if (Input.GetKeyDown(newGameKey)) { NewGame(); return; }
        if (Input.GetKeyDown(pathToggleKey))
        {
            showAIPath = !showAIPath;
            ai.ShowPath = showAIPath;
            ShowMessage(showAIPath ? "Chemin de l'IA affiché" : "Chemin de l'IA caché", 2f);
        }
        if (state == State.Ready || state == State.Won || state == State.Lost)
        {
            if (Input.GetKeyDown(previewFireKey)) PlayerWinsFeedback("victoire");
            if (Input.GetKeyDown(previewConfettiKey)) AiWinsFeedback("defaite");
        }
        if (Input.GetKeyDown(gridDebugKey)) grid.SetDebugVisible(!grid.DebugVisible);
        if (Input.GetKeyDown(placeIsibKey))
        {
            placingIsib = !placingIsib;
            ShowMessage(placingIsib ? "Clique à l'endroit de l'ISIB" : "Placement de l'ISIB annulé", 4f);
        }
        if (placingIsib)
        {
            if (Input.GetMouseButtonDown(0) && MouseOnMap(out Vector3 p))
            {
                placingIsib = false;
                SetIsib(p, true);
                NewGame();
            }
            return;
        }

        ai.speed = aiSpeed;
        switch (state)
        {
            case State.Ready:
                if (Input.GetKeyDown(startKey)) StartAITurn();
                break;

            case State.AITurn:
                timer -= Time.deltaTime;
                if (ai.Move(Time.deltaTime) && GameVisuals.FlatDistance(ai.transform.position, grid.CellCenter(goalCell)) < 0.02f)
                {
                    state = State.Lost;
                    ai.ClearPath();
                    AiWinsFeedback("defaite");
                    recorder.End($"DÉFAITE : l'IA a atteint l'ISIB pendant son tour {aiTurn}.");
                    break;
                }
                if (timer <= 0f) StartPlayerTurn();
                break;

            case State.PlayerTurn:
                float before = timer;
                timer -= Time.deltaTime;
                Countdown(before, timer);
                Vector3 wp = Vector3.zero;
                bool seen = detector != null && detector.TryGetPosition(out wp);
                TrackDetection(seen);
                if (Input.GetMouseButton(0) && MouseOnMap(out Vector3 gp)) TryPlaceGodzilla(gp, "souris");
                // Pièce physique vue par la webcam : on ne replace que si elle a vraiment bougé
                // (évite de recalculer le chemin à chaque image à cause du petit tremblement).
                else if (seen && (!godzilla.IsPlaced || GameVisuals.FlatDistance(wp, godzilla.Position) > 0.01f))
                    TryPlaceGodzilla(wp, "webcam");
                if (Input.GetKeyDown(startKey) || timer <= 0f)
                {
                    // Tour terminé en avance : les secondes non jouées sont retirées du chrono général,
                    // pour que l'IA ait toujours le même nombre de tours (finir tôt ne pénalise pas).
                    if (useGameClock && timer > 0f)
                    {
                        clockLeft -= timer;
                        if (clockLeft <= 0f) { clockLeft = 0f; EndByClock(); break; }
                    }
                    StartAITurn();
                }
                break;
        }
    }

    void SetTestMode(bool on)
    {
        testMode = on;
        effects.Clear();
        music.StopMusic(true);
        ClearTestTraces();
        testSeen = false;
        godzilla.Hide();
        if (on)
        {
            ai.ClearPath();
            UpdateBlocked();
        }
        else NewGame(); // on repart sur une partie propre
    }

    void UpdateTestMode()
    {
        if (Input.GetKeyDown(KeyCode.Backspace)) ClearTestTraces();

        if (detector != null && detector.TryGetPosition(out Vector3 p))
        {
            godzilla.Place(p, grid.GroundY); // pas de règles : il suit partout
            if (GameVisuals.FlatDistance(p, lastTrail) > 0.03f)
            {
                AddTrace(p, 0.012f, new Color(0f, 1f, 0.3f, 0.9f)); // vert : vu ici
                lastTrail = p;
            }
            testSeen = true;
        }
        else if (testSeen)
        {
            // Vient d'être perdu : point orange à la dernière position connue
            if (godzilla.IsPlaced) AddTrace(godzilla.Position, 0.025f, new Color(1f, 0.5f, 0f, 0.95f));
            testSeen = false;
        }
    }

    void AddTrace(Vector3 p, float radius, Color c)
    {
        var d = GameVisuals.MakeDisc("Trace test", transform, radius, c, 3008);
        d.transform.position = new Vector3(p.x, grid.GroundY + 0.003f, p.z);
        testTraces.Add(d);
    }

    void ClearTestTraces()
    {
        foreach (var t in testTraces) Destroy(t);
        testTraces.Clear();
        lastTrail = new Vector3(999f, 0f, 999f);
    }

    void NewGame()
    {
        if (state == State.Error && !grid.IsBuilt) return;
        if (recorder != null) recorder.End("Partie abandonnée (N ou mode test).");
        if (voice != null) voice.Stop();
        if (effects != null) effects.Clear();
        if (life != null) life.Calm();
        if (music != null) music.StopMusic(true);
        placedBy = "";

        rubble.Clear();
        foreach (var r in rubbleVisuals) Destroy(r);
        rubbleVisuals.Clear();
        godzilla.Hide();
        UpdateBlocked();

        // Départ au hasard parmi les cases de rue assez loin de l'ISIB
        var cells = grid.AllWalkable();
        Vector3 goal = grid.CellCenter(goalCell);
        var far = cells.FindAll(c => GameVisuals.FlatDistance(grid.CellCenter(c), goal) >= minStartDistance);
        if (far.Count == 0) far = cells;
        ai.PlaceAt(far[Random.Range(0, far.Count)]);

        PreviewPath();
        state = State.Ready;
        clockLeft = gameClockMinutes * 60f;
        ShowMessage("Nouvelle partie", 2f);
    }

    void StartAITurn()
    {
        bool first = state == State.Ready;
        bool timeUp = state == State.PlayerTurn && timer <= 0f;
        if (first) BeginRecording();
        aiTurn++;

        UpdateBlocked();
        var path = AStar.FindPath(grid, ai.CurrentCell, goalCell);
        LogTurnStart(path);
        if (path == null)
        {
            state = State.Won;
            PlayerWinsFeedback("victoire");
            ai.ClearPath();
            recorder.End($"VICTOIRE : plus aucun chemin au début du tour {aiTurn} de l'IA.");
            return;
        }
        ai.SetPath(path);
        timer = turnSeconds;
        state = State.AITurn;

        // Voix : départ, fin du tour du joueur, et « bien joué » si Godzilla a rallongé le chemin
        if (first) { voice.Say("debut", true); music.StartMusic(); }
        else
        {
            voice.Say(timeUp ? "temps_ecoule" : "tour_ia", true);
            if (pathAtPlayerTurnStart > 0f && PathLength(path) > pathAtPlayerTurnStart + 0.15f) voice.Say("detour");
        }
    }

    /// Compte à rebours parlé à la fin du tour du joueur : 5, 4, 3, 2, 1 (un chiffre par seconde).
    void Countdown(float before, float now)
    {
        for (int k = 5; k >= 1; k--)
            if (before > k && now <= k) voice.Say(k.ToString(), true);
    }

    void StartPlayerTurn()
    {
        // Là où Godzilla était, il laisse des décombres (s'il n'y en a pas déjà au même endroit).
        if (leaveRubble && godzilla.IsPlaced)
        {
            bool already = rubble.Exists(r => GameVisuals.FlatDistance(r, godzilla.Position) < 0.005f);
            if (!already)
            {
                rubble.Add(godzilla.Position);
                var v = GameVisuals.MakeRubble("Décombres", transform, godzillaRadius, 3002);
                v.transform.position = new Vector3(godzilla.Position.x, grid.GroundY + 0.002f, godzilla.Position.z);
                rubbleVisuals.Add(v);
            }
        }
        timer = playerTurnSeconds;
        state = State.PlayerTurn;
        PreviewPath();
        refusedThisTurn = 0;
        detFrames = detSeenFrames = detLosses = detLossShots = 0;
        detBlobSum = 0;
        detWasSeen = detector != null && detector.TryGetPosition(out _);
        UpdateBlocked();
        float left = PathLength(AStar.FindPath(grid, ai.CurrentCell, goalCell));
        pathAtPlayerTurnStart = left;
        voice.Say("tour_joueur", true);
        if (left >= 0f && left <= aiSpeed * turnSeconds) voice.Say("ia_proche");
        recorder.Log($"  fin du tour IA {aiTurn} : IA en {P(ai.transform.position)}, reste {left:F2} u jusqu'à l'ISIB. → tour du joueur");
        recorder.Shot($"joueur{aiTurn}");
    }

    void TryPlaceGodzilla(Vector3 p, string source)
    {
        if (GameVisuals.FlatDistance(p, ai.transform.position) < godzillaRadius + ai.radius)
        {
            ShowMessage("Trop près de l'IA : Godzilla ne peut pas l'écraser !", 2f);
            voice.Say("trop_pres_ia", false, 4f);
            refusedThisTurn++;
            return;
        }
        if (GameVisuals.FlatDistance(p, grid.CellCenter(goalCell)) < godzillaRadius + 0.035f)
        {
            ShowMessage("Interdit de bloquer l'ISIB lui-même !", 2f);
            voice.Say("trop_pres_isib", false, 4f);
            refusedThisTurn++;
            return;
        }
        godzilla.Place(p, grid.GroundY);
        placedBy = source;
        PreviewPath();
    }

    // -------------------------------------------------------------------------------------
    // Enregistrement de la partie
    // -------------------------------------------------------------------------------------

    void BeginRecording()
    {
        aiTurn = 0;
        recorder.Begin();
        startPathLength = FreePathLength();
        float perTurn = aiSpeed * turnSeconds;
        recorder.Log("=== NOUVELLE PARTIE ===");
        recorder.Log($"Réglages : aiSpeed {aiSpeed} u/s, tour IA {turnSeconds} s (= {perTurn:F2} u par tour), tour joueur {playerTurnSeconds} s, " +
                     $"godzillaRadius {godzillaRadius}, leaveRubble {leaveRubble}, minStartDistance {minStartDistance}");
        if (detector != null)
            recorder.Log($"Détection : teinte {detector.targetHue} ± {detector.hueTolerance}, saturation > {detector.minSaturation}, " +
                         $"luminosité > {detector.minValue}, écart fond {detector.backgroundDiff}, tache min {detector.minBlobPixels} px, " +
                         $"lissage {detector.smoothing}, zone morte {detector.deadZone}, point {detector.positionMode}");
        recorder.Log($"Départ IA {P(ai.transform.position)}, ISIB {P(grid.CellCenter(goalCell))}, " +
                     $"vol d'oiseau {GameVisuals.FlatDistance(ai.transform.position, grid.CellCenter(goalCell)):F2} u");
        recorder.Log($"Chemin le plus court sans blocage : {startPathLength:F2} u ≈ {startPathLength / perTurn:F1} tours de l'IA pour arriver");
    }

    void LogTurnStart(List<int> path)
    {
        if (!recorder.Active) return;
        float free = FreePathLength();
        string gz = godzilla.IsPlaced ? $"Godzilla en {P(godzilla.Position)} ({placedBy})" : "Godzilla non placé";
        string len = path == null ? "AUCUN CHEMIN" : $"chemin {PathLength(path):F2} u (sans blocage {free:F2} u, détour +{PathLength(path) - free:F2} u)";
        if (aiTurn > 1 && detFrames > 0)
            recorder.Log($"  détection pendant le tour du joueur : pièce vue {100f * detSeenFrames / detFrames:F0} % du temps, " +
                         $"perdue {detLosses} fois, tache moyenne {(detSeenFrames > 0 ? detBlobSum / detSeenFrames : 0)} px");
        recorder.Log($"Tour IA {aiTurn} : {len}. {gz}, décombres {rubble.Count}, placements refusés {refusedThisTurn}");
        recorder.Shot($"ia{aiTurn}");
    }

    /// Suit la détection webcam pendant le tour du joueur : pourcentage de temps où la pièce
    /// est vue, et à chaque perte une ligne dans le journal (+ image webcam, 3 par tour au plus).
    void TrackDetection(bool seen)
    {
        if (!recorder.Active || detector == null) return;
        detFrames++;
        if (seen) { detSeenFrames++; detBlobSum += detector.BlobSize; }
        if (detWasSeen && !seen)
        {
            detLosses++;
            detLostAt = Time.time;
            recorder.Log($"    ! Godzilla PERDU par la webcam (tour {aiTurn}, {Mathf.CeilToInt(timer)} s restantes) : {detector.DebugStats}");
            if (detLossShots < 3) { detLossShots++; recorder.Shot($"perdu{aiTurn}"); }
        }
        else if (!detWasSeen && seen && detFrames > 1)
            recorder.Log($"    Godzilla retrouvé" + (detLosses > 0 ? $" après {Time.time - detLostAt:F1} s" : "") +
                         $" : tache {detector.BlobSize} px");
        detWasSeen = seen;
    }

    /// Longueur du plus court chemin actuel de l'IA en ignorant tous les blocages.
    float FreePathLength()
    {
        grid.SetBlockedZones(new List<Vector3>(), new List<float>());
        float l = PathLength(AStar.FindPath(grid, ai.CurrentCell, goalCell));
        UpdateBlocked();
        return l;
    }

    float PathLength(List<int> path)
    {
        if (path == null) return -1f;
        float l = 0f;
        for (int i = 1; i < path.Count; i++) l += GameVisuals.FlatDistance(grid.CellCenter(path[i - 1]), grid.CellCenter(path[i]));
        return l;
    }

    static string P(Vector3 p) => $"({p.x:F2}; {p.z:F2})";

    /// Recalcule et affiche le chemin que l'IA prendrait avec les blocages actuels.
    void PreviewPath()
    {
        UpdateBlocked();
        var path = AStar.FindPath(grid, ai.CurrentCell, goalCell);
        bool wasTrapped = aiTrapped;
        aiTrapped = path == null;
        if (aiTrapped && !wasTrapped && state == State.PlayerTurn && voice != null) voice.Say("ia_coincee", false, 5f);
        if (aiTrapped) ai.ClearPath();
        else ai.SetPath(path);
    }

    void UpdateBlocked()
    {
        var centers = new List<Vector3>(rubble);
        var radii = new List<float>();
        for (int i = 0; i < rubble.Count; i++) radii.Add(godzillaRadius);
        if (godzilla.IsPlaced) { centers.Add(godzilla.Position); radii.Add(godzillaRadius); }
        grid.SetBlockedZones(centers, radii);
    }

    void SetIsib(Vector3 p, bool save)
    {
        goalCell = grid.NearestWalkable(p);
        isibPosition = new Vector3(p.x, 0f, p.z);
        Vector3 c = grid.CellCenter(goalCell, 0.005f);
        isibMarker.transform.position = c;
        GameVisuals.SetCircle(isibRing, c, 0.05f);
        if (save)
        {
            PlayerPrefs.SetFloat(IsibKey + "_x", p.x);
            PlayerPrefs.SetFloat(IsibKey + "_z", p.z);
            PlayerPrefs.Save();
            Debug.Log($"ISIB placé en X = {p.x:F3}, Z = {p.z:F3} (à recopier dans 'Isib Position' pour le garder sur un autre PC).");
        }
    }

    bool MouseOnMap(out Vector3 p) => GameVisuals.ScreenToGround(cam, Input.mousePosition, grid.GroundY, out p);

    // -------------------------------------------------------------------------------------
    // Affichage texte (projeté)
    // -------------------------------------------------------------------------------------

    /// Colore en vert le parc de la carte (matériau « Parc » du modèle 3D) et mémorise son
    /// centre (pour y afficher le chrono). La couleur est changée seulement pendant le Play.
    void TintPark()
    {
        int n = 0;
        var bounds = new Bounds();
        bool haveBounds = false;
        foreach (var r in FindObjectsOfType<Renderer>())
        {
            var shared = r.sharedMaterials;
            for (int k = 0; k < shared.Length; k++)
            {
                if (shared[k] == null || !shared[k].name.StartsWith("Parc")) continue;
                // Centre du parc : sommets de la partie du maillage qui utilise ce matériau
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable && k < mf.sharedMesh.subMeshCount)
                {
                    var v = mf.sharedMesh.vertices;
                    foreach (int t in mf.sharedMesh.GetTriangles(k))
                    {
                        Vector3 w = r.transform.TransformPoint(v[t]);
                        if (!haveBounds) { bounds = new Bounds(w, Vector3.zero); haveBounds = true; }
                        else bounds.Encapsulate(w);
                    }
                }
                if (parkColor.a > 0f)
                {
                    var m = r.materials[k]; // copie propre à cet objet
                    if (m.HasProperty("_Color")) m.color = parkColor;
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", parkColor);
                    n++;
                }
            }
        }
        if (haveBounds) parkCenter = bounds.center;
        Debug.Log((n > 0 ? $"Parc colorié ({n} matériau(x))." : "Parc non colorié.") +
                  (haveBounds ? $" Centre du parc : {bounds.center}" : " Centre du parc introuvable : chrono en haut de la carte."));
    }

    // -------------------------------------------------------------------------------------
    // Chrono de partie
    // -------------------------------------------------------------------------------------

    /// Texte noir posé à plat dans le parc, tourné pour être lisible depuis le projecteur.
    void MakeClockText()
    {
        var go = new GameObject("Chrono");
        go.transform.SetParent(transform, false);
        clockText = go.AddComponent<TextMesh>();
        Font f = null;
        try { f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
        if (f == null) try { f = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
        clockText.font = f;
        clockText.fontSize = 100;
        clockText.fontStyle = FontStyle.Bold;
        clockText.anchor = TextAnchor.MiddleCenter;
        clockText.alignment = TextAlignment.Center;
        clockText.color = Color.black;
        var mr = go.GetComponent<MeshRenderer>();
        if (f != null) { mr.sharedMaterial = new Material(f.material) { renderQueue = 3020 }; }
        PlaceClockText();
    }

    void PlaceClockText()
    {
        if (clockText == null) return;
        Vector3 c = parkCenter ?? new Vector3(0.25f, 0f, 3.5f);
        clockText.transform.position = new Vector3(c.x, grid.GroundY + 0.006f, c.z);
        float yaw = cam != null ? cam.transform.eulerAngles.y : 0f;
        clockText.transform.rotation = Quaternion.Euler(90f, yaw, 0f);
        clockText.characterSize = clockTextSize / 10f;
        clockText.gameObject.SetActive(useGameClock);
    }

    void UpdateClockText()
    {
        if (clockText == null) return;
        clockText.gameObject.SetActive(useGameClock);
        float t = Mathf.Max(0f, clockLeft);
        int sec = Mathf.CeilToInt(t);
        clockText.text = $"{sec / 60}:{sec % 60:00}";
    }

    /// Godzilla gagne : jingle de victoire, la ville prend feu, rugissement, puis l'annonce.
    void PlayerWinsFeedback(string voiceId)
    {
        music.StopMusic();
        voice.Stop();
        music.PlaySfx("jingle_victoire");
        effects.Fire(ai.transform.position, grid.GroundY);
        if (life != null) life.Panic(ai.transform.position);
        music.PlaySfx("rugissement", 2.0f);
        voice.SayAfter(voiceId, 4.6f);
    }

    /// L'IA gagne : jingle de défaite, confettis à l'ISIB, puis l'annonce.
    void AiWinsFeedback(string voiceId)
    {
        music.StopMusic();
        voice.Stop();
        music.PlaySfx("jingle_defaite");
        effects.Confetti(grid.CellCenter(goalCell), grid.GroundY);
        voice.SayAfter(voiceId, 2.5f);
    }

    /// Fin du chrono : selon le réglage, Godzilla gagne (il a tenu) ou l'IA gagne.
    void EndByClock()
    {
        ai.ClearPath();
        if (clockTimeoutPlayerWins)
        {
            state = State.Won;
            PlayerWinsFeedback("chrono_victoire");
            recorder.End($"VICTOIRE (fin du chrono) pendant le tour {aiTurn}.");
        }
        else
        {
            state = State.Lost;
            AiWinsFeedback("chrono_defaite");
            recorder.End($"DÉFAITE (fin du chrono) pendant le tour {aiTurn}.");
        }
        ShowMessage("FIN DU CHRONO !", 6f);
    }

    /// Appelé par le tableau des réglages : applique tout de suite les nouvelles valeurs.
    public void ApplySettings()
    {
        if (ai != null) { ai.speed = aiSpeed; ai.ShowPath = showAIPath; }
        if (godzilla != null) godzilla.SetRadius(godzillaRadius);
        if (grid != null && grid.IsBuilt && ai != null && (state == State.Ready || state == State.PlayerTurn)) PreviewPath();
        if (state == State.Ready || state == State.Error) clockLeft = gameClockMinutes * 60f;
        PlaceClockText();
    }

    void ShowMessage(string m, float seconds)
    {
        message = m;
        messageUntil = Time.time + seconds;
    }

    void OnGUI()
    {
        if (calibrator != null && calibrator.IsCalibrating) return;
        if (detector != null && detector.IsBusy) return;
        if (settings != null && settings.IsOpen) return;
        if (barStyle == null)
        {
            barStyle = new GUIStyle(GUI.skin.box) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            barStyle.normal.textColor = Color.white;
            msgStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            msgStyle.normal.textColor = Color.yellow;
        }

        string bar;
        switch (state)
        {
            case State.Ready: bar = "GODZILLA ROYALE  —  Espace : commencer   |   N : nouvelle partie   F : mode test   O : réglages   K : calibrer webcam   V : webcam"; break;
            case State.AITurn: bar = $"TOUR DE L'IA  —  {Mathf.CeilToInt(timer)} s"; break;
            case State.PlayerTurn:
                bar = $"À TOI !  Place Godzilla (clic)  —  {Mathf.CeilToInt(timer)} s   |   Espace : terminer le tour";
                if (aiTrapped) bar += "   —   L'IA est bloquée !";
                break;
            case State.Won: bar = "VICTOIRE !  L'IA est encerclée.   N : rejouer"; break;
            case State.Lost: bar = "DÉFAITE…  L'IA a atteint l'ISIB.   N : rejouer"; break;
            default: bar = "Erreur : voir la Console"; break;
        }
        if (placingIsib) bar = "PLACEMENT DE L'ISIB : clique à son emplacement   (I : annuler)";
        if (testMode)
            bar = "MODE TEST  —  " + (testSeen ? $"Godzilla VU ({detector.BlobSize} px, confiance {detector.Confidence:P0})" : "Godzilla PERDU") +
                  "   |   vert = vu, orange = perdu ici   |   Retour arrière : effacer   F : quitter";

        GUI.color = Color.white;
        GUI.Box(new Rect(10, Screen.height - 60, Screen.width - 20, 50), bar, barStyle);
        if (Time.time < messageUntil)
            GUI.Label(new Rect(10, Screen.height - 105, Screen.width - 20, 40), message, msgStyle);
    }
}
