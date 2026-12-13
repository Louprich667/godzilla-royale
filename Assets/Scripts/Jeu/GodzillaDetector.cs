using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// Détection de la pièce Godzilla par la webcam (réalité mixte).
///
/// PRINCIPE (à chaque image analysée, ~10 fois par seconde) :
///  1. Masque de couleur : on garde les pixels dont la TEINTE (H de HSV) est proche de celle
///     de la pièce. HSV plutôt que RGB : la teinte change peu quand la lumière change.
///  2. On retire ce qui avait DÉJÀ cette couleur sur la photo du FOND (maquette sans la pièce) :
///     les points bleus de la carte, etc. Il ne reste que ce qui est nouveau = la pièce.
///     On retire aussi tout ce qui est hors du socle.
///  3. Plus grande tache : le plus grand groupe de pixels voisins restants. Son centre est
///     la position de la pièce dans l'image.
///  4. Image -> carte : une homographie (même calcul que pour le projecteur) transforme ce
///     point en (X, Z) sur la carte. Elle est calculée avec 4 PASTILLES que le projecteur
///     affiche à des endroits connus de la carte, et que l'on clique sur la photo webcam
///     (les coins du socle ne sont pas tous visibles par la webcam).
///
/// RÉGLAGE AUTOMATIQUE : à chaque Play, et avec la touche K (si le trépied a bougé) :
///  compte à rebours (retirer Godzilla), photo du fond, puis les 4 pastilles projetées une
///  par une et retrouvées par différence d'images (voir AutoCalibrate).
/// RÉGLAGE MANUEL (secours, sauvegardé à côté de la calibration du projecteur) :
///  V : photo webcam (le jeu se met en pause). Dans cette vue :
///    M : le projecteur affiche 4 pastilles, nouvelle photo, puis clique-les dans l'ordre
///    B : SANS la pièce sur la maquette -> apprendre le fond
///    T : AVEC la pièce -> clique dessus pour apprendre sa couleur
///  V : fermer (la détection en direct reprend)
public partial class GodzillaDetector : MonoBehaviour
{
    [Header("Webcam")]
    [Tooltip("Une partie du nom de la webcam à utiliser")]
    public string webcamNameContains = "C270";
    public int requestedWidth = 1280;
    public int requestedHeight = 720;
    [Tooltip("Cocher si la webcam filme la maquette à l'envers : on retourne l'affichage de 180°")]
    public bool rotateDisplay180 = false; // webcam sur trépied (2026-12) : image à l'endroit

    [Header("Pastilles de repérage (fractions du socle)")]
    [Tooltip("Marge gauche/droite des pastilles (0 = bord du socle)")]
    [Range(0f, 0.45f)] public float markerSideMargin = 0.15f;
    [Tooltip("Marge du haut (côté coins rouge/jaune)")]
    [Range(0f, 0.45f)] public float markerTop = 0.15f;
    [Tooltip("Jusqu'où descendent les pastilles (1 = bas du socle, que la webcam ne voit pas)")]
    [Range(0.3f, 1f)] public float markerBottom = 0.6f;
    public float markerRadius = 0.045f;

    [Header("Couleur de la pièce (apprise avec T)")]
    [Range(0f, 1f)] public float targetHue = 0.6f;
    [Tooltip("Écart de teinte accepté (0.06 ≈ ±22°)")]
    [Range(0.01f, 0.25f)] public float hueTolerance = 0.06f;
    [Range(0f, 1f)] public float minSaturation = 0.35f;
    [Range(0f, 1f)] public float minValue = 0.15f;
    [Tooltip("Autour de chaque pixel 'déjà de cette couleur' sur le fond, on ignore aussi N cases")]
    public int backgroundGrow = 2;
    [Tooltip("Écart minimal de couleur avec la photo du fond (R+G+B) pour qu'un pixel compte. 0 = désactivé")]
    public int backgroundDiff = 70;

    [Header("Analyse")]
    [Tooltip("On analyse 1 pixel sur N dans chaque direction")]
    public int step = 2;
    [Tooltip("Taille minimale de la tache (en pixels analysés)")]
    public int minBlobPixels = 12;
    public float analysisInterval = 0.05f;
    [Tooltip("Quel point de la tache bleue donne la position de Godzilla (dépend de la place de la webcam " +
             "et de ce qui est bleu). Modifiable pendant le Play, en mode test (F), pour comparer.")]
    public PositionMode positionMode = PositionMode.Centre;
    public enum PositionMode
    {
        Centre,          // centre de la tache : webcam au-dessus + seul le SOCLE est bleu (cas idéal)
        PiedEnBas,       // bas de la tache : webcam basse et en biais (trépied)
        PiedVersCentre   // partie la plus proche du centre de l'image : webcam au-dessus + objet haut tout bleu (bouteille)
    }
    [Tooltip("Nombre de lignes du bas de la tache moyennées pour trouver le pied")]
    public int footRows = 4;

    [Header("Stabilisation (anti-tremblement)")]
    [Tooltip("En dessous de ce déplacement (unités carte), on considère que la pièce n'a pas bougé : c'est du bruit")]
    public float deadZone = 0.012f;
    [Tooltip("Au-delà de ce saut, la nouvelle position doit être confirmée sur plusieurs images (évite les sauts vers une tache parasite)")]
    public float jumpDistance = 0.08f;
    public int jumpConfirmFrames = 3;
    [Tooltip("0 = suit instantanément, 0.9 = très lissé (plus de retard)")]
    [Range(0f, 0.95f)] public float smoothing = 0.5f;
    [Header("Calibration automatique de la webcam")]
    [Tooltip("À chaque Play : repérage + fond automatiques (retirer Godzilla de la maquette)")]
    public bool autoCalibrateOnStart = true;
    [Tooltip("Relance la calibration automatique (si le trépied a bougé)")]
    public KeyCode autoKey = KeyCode.K;
    [Tooltip("Temps laissé au joueur pour retirer Godzilla avant les photos")]
    public float autoCountdown = 3f;
    [Tooltip("Attente après chaque changement d'image projetée (retard de la webcam)")]
    public float autoSettle = 1.0f;

    public KeyCode viewKey = KeyCode.V;
    [Tooltip("Dans la vue webcam (V) : repérage MANUEL en cliquant les 4 pastilles (secours)")]
    public KeyCode markersKey = KeyCode.M;
    public KeyCode backgroundKey = KeyCode.B;
    public KeyCode colorKey = KeyCode.T;

    // --- Repérage image -> carte ---
    // Points de repérage : position dans l'image webcam (0..1) <-> position sur la carte (X, Z).
    // 4 points en manuel (M), jusqu'à 12 en automatique (K) : plus il y en a, plus c'est précis
    // partout (l'homographie est alors ajustée « au mieux » sur tous les points).
    readonly List<Vector2> markerUV = new List<Vector2>();
    readonly List<Vector2> markerMap = new List<Vector2>();
    bool haveMarkers => markerUV.Count >= 4;
    double[] imageToMap;
    [Tooltip("Tolérance autour du socle (unités carte) : une pièce posée tout au bord (ex. coin du Jardin botanique) reste détectée malgré la petite erreur du repérage webcam")]
    public float socleMargin = 0.08f;
    bool[] insideSocle;                              // case d'analyse -> dans le socle ?

    // --- Fond (photo sans la pièce) ---
    Color32[] background;
    bool[] ignore;                                   // case d'analyse -> à ignorer

    // --- Webcam / état ---
    WebcamSource cam; // webcam lue par ffmpeg (ou WebCamTexture en secours), voir WebcamSource.cs
    Color32[] pixels;
    ProjectionCalibrator calibrator;
    enum View { Hidden, Watching, ShowingMarkers, ClickMarkers, ClickColor, Auto }
    View view = View.Hidden;
    int clickIndex;
    float markersPhotoAt;
    GameObject[] markerObjects;

    bool found;
    Vector2 foundUV;
    Vector3 foundMap;
    int foundSize;
    float nextAnalysis;
    string info = "";

    Texture2D snapshot, maskTex, pixel;
    Color32[] maskPixels;
    GUIStyle style;

    static readonly string[] names = { "ROUGE", "VERT", "BLEU", "JAUNE" };
    static readonly Color[] colors = { Color.red, Color.green, Color.blue, Color.yellow };

    /// Vrai quand la vue webcam (ou le repérage) est en cours : le jeu se met en pause.
    public bool IsBusy => view != View.Hidden;

    /// Position de la pièce sur la carte, si elle est vue en ce moment.
    /// (position stabilisée : voir UpdateStable)
    public bool TryGetPosition(out Vector3 p)
    {
        p = stableMap;
        return hasStable && imageToMap != null && Time.time - lastSeenTime < 0.5f;
    }

    /// Taille de la tache vue sur la dernière image (0 si rien) : pour le mode test.
    public int BlobSize => found ? foundSize : 0;

    // --- Diagnostic (journal des parties) : que deviennent les pixels de la bonne couleur ? ---
    // Sur la dernière image analysée, dans le socle :
    int statColor;     // pixels qui ont la couleur de la pièce
    int statIgnored;   // ... rejetés car à un endroit qui avait déjà cette couleur sur le fond
    int statUnchanged; // ... rejetés car trop proches de la photo du fond (backgroundDiff)
    int statKept;      // ... gardés
    bool[] lastMask;   // masque de la dernière analyse (pour l'image de diagnostic)
    int lastGw, lastStep;

    /// Appelé par le tableau des réglages quand un réglage de couleur change : les zones à
    /// ignorer (déjà de la couleur de la pièce sur le fond) sont recalculées.
    public void SettingsChanged()
    {
        // Teinte changée à la main dans O (ex. Godzilla mauve) : nouvelle référence pour l'apprentissage
        // en ligne, sinon il ramènerait la teinte vers l'ancienne couleur (± maxHueDrift).
        if (baseHue >= 0f && Mathf.Abs(Mathf.DeltaAngle(baseHue * 360f, targetHue * 360f)) / 360f > maxHueDrift) baseHue = targetHue;
        BuildIgnore();
        if (pixels != null) AnalyseBuffer();
    }

    /// Résumé lisible de la dernière analyse, pour le journal.
    public string DebugStats =>
        $"couleur {statColor} px (ignorés fond {statIgnored}, pas assez différents du fond {statUnchanged}, gardés {statKept}), " +
        $"plus grande tache {foundSize} px (minimum {minBlobPixels})" +
        (useFuzzy ? $", confiance floue {Confidence:P0}, teinte apprise {targetHue:F3}" : "");

    /// Enregistre l'image webcam actuelle avec, par-dessus : en MAGENTA les pixels gardés,
    /// en sombre les zones ignorées, et une croix VERTE à la position trouvée.
    public void SaveDebugImage(string path)
    {
        if (cam == null || pixels == null || pixels.Length != cam.width * cam.height) return;
        int w = cam.width, h = cam.height;
        var outPx = (Color32[])pixels.Clone();
        if (lastMask != null && lastStep > 0)
        {
            int s = lastStep;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int gx = x / s, gy = y / s;
                    if (gx >= lastGw) continue;
                    int gi = gy * lastGw + gx;
                    if (gi >= lastMask.Length) continue;
                    int pi = y * w + x;
                    if (lastMask[gi]) outPx[pi] = new Color32(255, 0, 255, 255);
                    else if (ignore != null && gi < ignore.Length && ignore[gi])
                        outPx[pi] = new Color32((byte)(outPx[pi].r / 3), (byte)(outPx[pi].g / 3), (byte)(outPx[pi].b / 3), 255);
                }
        }
        if (found)
        {
            int cx = Mathf.RoundToInt(foundUV.x * w), cy = Mathf.RoundToInt(foundUV.y * h);
            for (int k = -25; k <= 25; k++)
                for (int t = -1; t <= 1; t++)
                {
                    int x1 = cx + k, y1 = cy + t, x2 = cx + t, y2 = cy + k;
                    if (x1 >= 0 && x1 < w && y1 >= 0 && y1 < h) outPx[y1 * w + x1] = new Color32(0, 255, 0, 255);
                    if (x2 >= 0 && x2 < w && y2 >= 0 && y2 < h) outPx[y2 * w + x2] = new Color32(0, 255, 0, 255);
                }
        }
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.SetPixels32(outPx);
        tex.Apply(false);
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Destroy(tex);
    }

    // --- Stabilisation ---
    bool hasStable;
    Vector3 stableMap, pendingMap;
    int pendingCount;
    float lastSeenTime = -999f;

    /// Filtre la position brute de chaque image :
    ///  - petit déplacement (< deadZone) : bruit de la webcam, on ne bouge pas ;
    ///  - déplacement moyen : on suit, avec un léger lissage ;
    ///  - grand saut (> jumpDistance) : il doit se répéter sur plusieurs images d'affilée
    ///    (une tache parasite d'une image ne fait donc pas sauter Godzilla).
    void UpdateStable()
    {
        if (!found || imageToMap == null) { pendingCount = 0; return; }
        lastSeenTime = Time.time;
        if (!hasStable) { stableMap = foundMap; hasStable = true; return; }

        float d = GameVisuals.FlatDistance(foundMap, stableMap);
        if (d < deadZone) { pendingCount = 0; return; }
        if (d > jumpDistance)
        {
            if (pendingCount > 0 && GameVisuals.FlatDistance(foundMap, pendingMap) < jumpDistance * 0.5f) pendingCount++;
            else pendingCount = 1;
            pendingMap = foundMap;
            if (pendingCount < jumpConfirmFrames) return;
            stableMap = foundMap; // saut confirmé : on y va directement
            pendingCount = 0;
            return;
        }
        pendingCount = 0;
        stableMap = Vector3.Lerp(foundMap, stableMap, smoothing);
    }

    // L'ancien calibrateur webcam (mis de côté) ouvre aussi la webcam au lancement, or une
    // webcam ne sert qu'à un programme à la fois : on le désactive avant son Start.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void DisableOldWebcamCalibrator()
    {
        foreach (var w in FindObjectsOfType<WebcamAutoCalibrator>())
        {
            w.enabled = false;
            Debug.Log("WebcamAutoCalibrator désactivé : la webcam sert maintenant à détecter Godzilla.");
        }
    }

    void Start()
    {
        calibrator = FindObjectOfType<ProjectionCalibrator>();
        pixel = new Texture2D(1, 1);
        pixel.SetPixel(0, 0, Color.white);
        pixel.Apply();
        Load();
        StartCoroutine(OpenWebcamThenCalibrate());
    }

    // Ouvre la webcam en essayant plusieurs méthodes, et garde la 1re qui envoie VRAIMENT des images :
    //  1-2. ffmpeg (fiable ; dans le Build, le module webcam de Unity perdait le flux : « Could not connect pins »)
    //  3-5. WebCamTexture de Unity (secours si ffmpeg n'est pas installé)
    IEnumerator OpenWebcamThenCalibrate()
    {
        var devices = WebCamTexture.devices;
        if (devices.Length == 0) { Debug.LogWarning("Aucune webcam détectée."); yield break; }
        int idx = 0;
        for (int i = 0; i < devices.Length; i++)
            if (devices[i].name.Contains(webcamNameContains)) idx = i;
        string dev = devices[idx].name;
        int rw = requestedWidth, rh = requestedHeight;

        var tries = new System.Collections.Generic.List<(string name, System.Func<WebcamSource> make)>
        {
            ("ffmpeg mjpeg 30 im/s", () => WebcamSource.Ffmpeg(dev, rw, rh, 30, true)),
            ("ffmpeg brut 10 im/s",  () => WebcamSource.Ffmpeg(dev, rw, rh, 10, false)),
            ("Unity 30 im/s", () => new WebcamSource(new WebCamTexture(dev, rw, rh, 30))),
            ("Unity 640x480", () => new WebcamSource(new WebCamTexture(dev, 640, 480, 30))),
            ("Unity par défaut", () => new WebcamSource(new WebCamTexture(dev))),
        };
        foreach (var t in tries)
        {
            cam = t.make();
            if (cam == null) { Debug.Log($"Webcam : {t.name} impossible (ffmpeg introuvable)."); continue; }
            cam.Play();
            // On attend une VRAIE image : la taille (cam.width) est annoncée même quand rien n'arrive.
            float t0 = Time.unscaledTime;
            bool ok = false;
            while (!ok && Time.unscaledTime - t0 < 6f) { yield return null; ok = cam.didUpdateThisFrame && cam.width >= 32; }
            if (ok)
            {
                lastFrameTime = Time.unscaledTime;
                Debug.Log($"Webcam utilisée pour Godzilla : {dev} ({cam.width}x{cam.height}, {t.name})");
                if (autoCalibrateOnStart) StartCoroutine(AutoCalibrate());
                yield break;
            }
            Debug.LogWarning($"Webcam : {t.name} n'envoie pas d'image, essai suivant.");
            cam.Release();
            cam = null;
            yield return null;
        }
        Debug.LogWarning("Webcam : aucune méthode n'a marché.");
    }

    void OnDestroy()
    {
        if (cam != null) cam.Release(); // arrête aussi ffmpeg
    }

    // -------------------------------------------------------------------------------------
    // Touches et clics
    // -------------------------------------------------------------------------------------

    void Update()
    {
        if (calibrator != null && calibrator.IsCalibrating) return;
        if (view == View.Auto) return; // calibration automatique en cours

        // F12 : image de diagnostic (magenta = pixels gardés, croix verte = position) pour comprendre une non-détection
        if (Input.GetKeyDown(KeyCode.F12) && cam != null)
        {
            diagCount++;
            string dir = System.IO.Path.Combine(Application.persistentDataPath, "diagnostic");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, $"diag_{diagCount:00}.png");
            SaveDebugImage(path);
            if (pixels != null && pixels.Length == cam.width * cam.height)
            {
                var raw = new Texture2D(cam.width, cam.height, TextureFormat.RGBA32, false);
                raw.SetPixels32(pixels); raw.Apply(false);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"brut_{diagCount:00}.png"), raw.EncodeToPNG());
                Destroy(raw);
            }
            Debug.Log($"Diagnostic webcam -> {path} | {DebugStats}");
            toast = $"Diagnostic webcam n°{diagCount} enregistré"; toastUntil = Time.unscaledTime + 2f;
        }

        if (Input.GetKeyDown(autoKey) && (view == View.Hidden || view == View.Watching) && cam != null)
        {
            StartCoroutine(AutoCalibrate());
            return;
        }

        if (Input.GetKeyDown(viewKey))
        {
            if (view == View.Hidden) { TakeSnapshot(); view = View.Watching; }
            else { ShowMarkers(false); view = View.Hidden; }
        }

        if (view == View.Watching || view == View.ClickColor || view == View.ClickMarkers)
        {
            if (Input.GetKeyDown(markersKey))
            {
                // On cache la photo, le projecteur affiche les pastilles, la photo est prise
                // un peu plus tard (la webcam a un léger retard).
                ShowMarkers(true);
                markersPhotoAt = Time.unscaledTime + 1.0f;
                view = View.ShowingMarkers;
            }
            if (Input.GetKeyDown(backgroundKey)) LearnBackground();
            if (Input.GetKeyDown(colorKey)) view = View.ClickColor;
        }

        if (view == View.ShowingMarkers && Time.unscaledTime >= markersPhotoAt)
        {
            TakeSnapshot();
            ShowMarkers(false);
            clickIndex = 0;
            markerUV.Clear(); markerMap.Clear();
            view = View.ClickMarkers;
        }

        if (Input.GetMouseButtonDown(0))
        {
            Vector2 uv = MouseToUV();
            if (view == View.ClickMarkers)
            {
                markerUV.Add(uv);
                markerMap.Add(MarkerMapPosition(clickIndex));
                clickIndex++;
                if (clickIndex >= 4)
                {
                    ComputeHomography();
                    BuildIgnore();
                    Save();
                    AnalyseBuffer();
                    info = "Repérage enregistré.";
                    view = View.Watching;
                }
            }
            else if (view == View.ClickColor)
            {
                LearnColor(uv);
                BuildIgnore();
                Save();
                AnalyseBuffer();
                view = View.Watching;
            }
        }

        // Pendant la vue webcam on n'analyse PAS les nouvelles images : elles contiennent la
        // vue webcam elle-même projetée sur la maquette (effet miroir infini).
        if (view == View.Hidden && cam != null && cam.isPlaying && cam.didUpdateThisFrame && Time.time >= nextAnalysis)
        {
            nextAnalysis = Time.time + analysisInterval;
            if (GrabFrame()) { AnalyseBuffer(); UpdateStable(); }
        }
    }

    // -------------------------------------------------------------------------------------
    // Pastilles de repérage
    // -------------------------------------------------------------------------------------

    /// Position sur la carte de la pastille i (même ordre que les coins : rouge en haut à
    /// gauche, vert en bas à gauche, bleu en bas à droite, jaune en haut à droite).
    Vector2 MarkerMapPosition(int i)
    {
        float u = (i == 0 || i == 1) ? markerSideMargin : 1f - markerSideMargin;
        float v = (i == 0 || i == 3) ? markerTop : markerBottom;
        // Interpolation entre les 4 coins du socle : R(0,0) J(1,0) V(0,1) B(1,1)
        Vector3 R = Corner(0), V = Corner(1), B = Corner(2), J = Corner(3);
        Vector3 top = Vector3.Lerp(R, J, u), bottom = Vector3.Lerp(V, B, u);
        Vector3 p = Vector3.Lerp(top, bottom, v);
        return new Vector2(p.x, p.z);
    }

    Vector3 Corner(int i)
    {
        if (calibrator != null && calibrator.worldCorners != null && calibrator.worldCorners[i] != null)
            return calibrator.worldCorners[i].position;
        // Valeurs du FBX, au cas où
        Vector3[] def = { new Vector3(-1.05f, 0, -0.028f), new Vector3(1.542f, 0, -0.028f),
                          new Vector3(1.542f, 0, 3.853f), new Vector3(-1.05f, 0, 3.853f) };
        return def[i];
    }

    void ShowMarkers(bool show)
    {
        if (markerObjects == null)
        {
            markerObjects = new GameObject[4];
            for (int i = 0; i < 4; i++)
                markerObjects[i] = GameVisuals.MakeDisc("Pastille " + names[i], transform, markerRadius, colors[i], 3100);
        }
        for (int i = 0; i < 4; i++)
        {
            Vector2 m = MarkerMapPosition(i);
            markerObjects[i].transform.position = new Vector3(m.x, 0.01f, m.y);
            markerObjects[i].SetActive(show);
        }
    }

    void ComputeHomography()
    {
        imageToMap = haveMarkers ? FitHomography(markerUV, markerMap) : null;
        insideSocle = null; // sera recalculé à la prochaine analyse
    }

    /// Homographie image -> carte ajustée AU MIEUX (moindres carrés) sur N >= 4 points.
    /// Même format que ProjectionCalibrator.SolveHomography (h33 = 1), donc ApplyHomography marche.
    /// Avec 4 points, on retombe exactement sur la solution classique.
    static double[] FitHomography(List<Vector2> src, List<Vector2> dst)
    {
        int n = src.Count;
        if (n < 4) return null;
        // Équations normales (AᵀA) h = Aᵀb, 8 inconnues
        var M = new double[8, 9];
        for (int i = 0; i < n; i++)
        {
            double x = src[i].x, y = src[i].y, u = dst[i].x, v = dst[i].y;
            double[] r1 = { x, y, 1, 0, 0, 0, -u * x, -u * y }, r2 = { 0, 0, 0, x, y, 1, -v * x, -v * y };
            for (int a = 0; a < 8; a++)
            {
                for (int b = 0; b < 8; b++) M[a, b] += r1[a] * r1[b] + r2[a] * r2[b];
                M[a, 8] += r1[a] * u + r2[a] * v;
            }
        }
        for (int col = 0; col < 8; col++) // Gauss-Jordan avec pivot
        {
            int piv = col;
            for (int r = col + 1; r < 8; r++) if (System.Math.Abs(M[r, col]) > System.Math.Abs(M[piv, col])) piv = r;
            if (System.Math.Abs(M[piv, col]) < 1e-15) return null;
            if (piv != col) for (int k = 0; k < 9; k++) { double t = M[col, k]; M[col, k] = M[piv, k]; M[piv, k] = t; }
            for (int r = 0; r < 8; r++)
            {
                if (r == col) continue;
                double f = M[r, col] / M[col, col];
                for (int k = col; k < 9; k++) M[r, k] -= f * M[col, k];
            }
        }
        var h = new double[8];
        for (int i = 0; i < 8; i++) h[i] = M[i, 8] / M[i, i];
        return h;
    }

    // -------------------------------------------------------------------------------------
    // Calibration AUTOMATIQUE (touche K, et au lancement)
    //
    // Principe : on ne cherche pas les pastilles par leur couleur (trop sensible à la lumière),
    // on cherche ce qui CHANGE. Toutes les pastilles sont d'abord projetées en NOIR (photo de
    // référence), puis on allume UNE pastille en BLANC et on reprend une photo : la seule
    // grosse différence entre les deux photos, c'est cette pastille.
    //  - 12 pastilles réparties sur toute la maquette (grille 4 x 3) : l'homographie est ajustée
    //    au mieux sur tous les points -> précise partout, y compris au fond.
    //  - chaque pastille est déplacée vers l'endroit de RUE le plus dégagé autour de sa place
    //    prévue : jamais sur un toit (vu en biais, un toit est décalé de plusieurs cm).
    //  - une pastille cachée par un bâtiment est simplement ignorée (il en faut au moins 6).
    // La photo prise avant, sans rien d'affiché par-dessus le jeu, devient le FOND (= touche B).
    // -------------------------------------------------------------------------------------

    [Tooltip("Grille des pastilles automatiques : nombre le long de la longueur du socle")]
    public int autoGridLong = 4;
    [Tooltip("Grille des pastilles automatiques : nombre le long de la largeur du socle")]
    public int autoGridWide = 3;
    [Tooltip("Rayon des pastilles automatiques (unités carte) : petit pour tenir dans une rue")]
    public float autoMarkerRadius = 0.035f;

    string autoMsg = "";          // message projeté pendant le compte à rebours
    string toast = "";            // message bref après la calibration
    float toastUntil;
    readonly List<GameObject> autoDiscs = new List<GameObject>();

    IEnumerator AutoCalibrate()
    {
        view = View.Auto;
        ShowMarkers(false);

        // La webcam doit avoir démarré (et régler son exposition)
        float t0 = Time.unscaledTime;
        while ((cam.width < 32 || Time.unscaledTime - t0 < 1f) && Time.unscaledTime - t0 < 10f) yield return null;
        if (cam.width < 32) { EndAuto(false, "webcam pas démarrée"); yield break; }

        // 1. Compte à rebours : retirer Godzilla
        for (float left = autoCountdown; left > 0f; left -= Time.unscaledDeltaTime)
        {
            autoMsg = $"Calibration webcam automatique\nRETIRE GODZILLA DE LA MAQUETTE\n{Mathf.CeilToInt(left)}";
            yield return null;
        }
        autoMsg = "";

        // 2. Photo du fond (rien par-dessus le jeu)
        yield return WaitFreshFrame();
        if (webcamSilent || pixels == null)
        { EndAuto(false, "la webcam n'envoie pas d'image (fermer Unity / Teams / Caméra, puis touche K)"); yield break; }
        var fond = (Color32[])pixels.Clone();

        // 3. Toutes les pastilles en noir = référence
        var targets = AutoTargets();
        SetAutoDiscs(targets, -1);
        yield return WaitFreshFrame();
        var reference = (Color32[])pixels.Clone();

        // 4. Une pastille blanche à la fois
        var uvs = new List<Vector2>();
        var maps = new List<Vector2>();
        for (int i = 0; i < targets.Count; i++)
        {
            SetAutoDiscs(targets, i);
            yield return WaitFreshFrame();
            if (webcamSilent) { SetAutoDiscs(targets, -2); EndAuto(false, "la webcam s'est arrêtée"); yield break; }
            if (FindChange(reference, pixels, out Vector2 uv)) { uvs.Add(uv); maps.Add(targets[i]); }
        }
        SetAutoDiscs(targets, -2);
        if (uvs.Count < 6) { EndAuto(false, $"seulement {uvs.Count} pastilles vues sur {targets.Count}"); yield break; }

        // 5. Ajustement + rejet des points aberrants (reflet, pastille à moitié cachée...)
        double[] h = null;
        float worst = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            h = FitHomography(uvs, maps);
            if (h == null) break;
            int worstI = -1; worst = 0f;
            for (int i = 0; i < uvs.Count; i++)
            {
                float e = Vector2.Distance(ProjectionCalibrator.ApplyHomography(h, uvs[i]), maps[i]);
                if (e > worst) { worst = e; worstI = i; }
            }
            if (worst < 0.025f || uvs.Count <= 6) break; // < ~6 mm : bon
            uvs.RemoveAt(worstI); maps.RemoveAt(worstI);
        }
        if (h == null) { EndAuto(false, "calcul impossible"); yield break; }

        // 6. Enregistrer
        markerUV.Clear(); markerUV.AddRange(uvs);
        markerMap.Clear(); markerMap.AddRange(maps);
        ComputeHomography();
        pixels = fond;
        background = (Color32[])fond.Clone();
        BuildIgnore();
        SaveBackground();
        Save();
        AnalyseBuffer();
        hasStable = false;
        Debug.Log($"Repérage auto : {uvs.Count}/{targets.Count} pastilles, erreur max {worst:F3} u.");
        EndAuto(true, $"{uvs.Count}/{targets.Count} pastilles");
    }

    void EndAuto(bool ok, string why)
    {
        autoMsg = "";
        view = View.Hidden;
        toast = ok ? $"Webcam calibrée ! ({why})" : $"Calibration webcam ratée ({why}).\nRéessaie avec K, ou V puis M pour cliquer à la main.";
        toastUntil = Time.unscaledTime + (ok ? 2.5f : 8f);
        Debug.Log("Calibration webcam automatique : " + (ok ? "OK, " : "ÉCHEC, ") + why);
    }

    /// Attend que l'image projetée ait eu le temps d'arriver dans la webcam, puis lit une image neuve.
    bool webcamSilent;
    int framesSeen; // compteur d'images webcam (diagnostic)
    float lastFrameTime; // 0 = webcam pas encore ouverte
    int diagCount;       // numéro des images F12

    IEnumerator WaitFreshFrame()
    {
        float until = Time.unscaledTime + autoSettle;
        while (Time.unscaledTime < until) yield return null;
        // Webcam muette (souvent : déjà utilisée par Unity ou une autre appli) : on abandonne après 4 s
        // au lieu de bloquer le jeu indéfiniment.
        float giveUp = Time.unscaledTime + 4f;
        while (!cam.didUpdateThisFrame && Time.unscaledTime < giveUp) yield return null;
        webcamSilent = !cam.didUpdateThisFrame;
        if (!webcamSilent) GrabFrame();
        else Debug.LogWarning($"Webcam muette : isPlaying={cam.isPlaying}, {cam.width}x{cam.height}, images reçues depuis le lancement : {framesSeen}");
    }

    /// Places des pastilles : grille régulière sur le socle, chaque point déplacé vers l'endroit
    /// de rue le plus dégagé à proximité (d'après la grille des rues du jeu).
    List<Vector2> AutoTargets()
    {
        var list = new List<Vector2>();
        var grid = GetComponent<StreetGrid>();
        Vector3 R = Corner(0), V = Corner(1), B = Corner(2), J = Corner(3);
        for (int a = 0; a < autoGridLong; a++)
            for (int b = 0; b < autoGridWide; b++)
            {
                float u = Mathf.Lerp(0.08f, 0.92f, autoGridLong == 1 ? 0.5f : a / (float)(autoGridLong - 1));
                float v = Mathf.Lerp(0.12f, 0.88f, autoGridWide == 1 ? 0.5f : b / (float)(autoGridWide - 1));
                Vector3 p = Vector3.Lerp(Vector3.Lerp(R, J, u), Vector3.Lerp(V, B, u), v);
                if (grid != null && grid.IsBuilt) p = MostOpenStreet(grid, p, 0.15f);
                list.Add(new Vector2(p.x, p.z));
            }
        return list;
    }

    /// Autour de p (rayon de recherche), la case de rue dont le voisinage est le plus « rue »,
    /// pour que la pastille entière tombe au sol. À score égal, la plus proche de p.
    Vector3 MostOpenStreet(StreetGrid grid, Vector3 p, float searchRadius)
    {
        int c0 = grid.NearestWalkable(p);
        if (c0 < 0) return p;
        float cs = grid.cellSize;
        int sr = Mathf.CeilToInt(searchRadius / cs), dr = Mathf.CeilToInt(autoMarkerRadius * 1.2f / cs);
        int x0 = grid.X(c0), y0 = grid.Y(c0);
        Vector3 best = grid.CellCenter(c0);
        float bestScore = -1f;
        for (int dy = -sr; dy <= sr; dy += 2)
            for (int dx = -sr; dx <= sr; dx += 2)
            {
                int x = x0 + dx, y = y0 + dy;
                if (!grid.InBounds(x, y) || !grid.IsWalkable(grid.Index(x, y))) continue;
                int ok = 0, tot = 0;
                for (int ey = -dr; ey <= dr; ey++)
                    for (int ex = -dr; ex <= dr; ex++)
                    {
                        if (ex * ex + ey * ey > dr * dr) continue;
                        tot++;
                        if (grid.InBounds(x + ex, y + ey) && grid.IsWalkable(grid.Index(x + ex, y + ey))) ok++;
                    }
                Vector3 c = grid.CellCenter(grid.Index(x, y));
                float score = ok / (float)tot - 0.1f * GameVisuals.FlatDistance(c, p) / searchRadius;
                if (score > bestScore) { bestScore = score; best = c; }
            }
        return best;
    }

    /// which = -1 : toutes en noir ; i : celle-là en blanc, les autres en noir ; -2 : tout caché.
    void SetAutoDiscs(List<Vector2> targets, int which)
    {
        while (autoDiscs.Count < targets.Count)
            autoDiscs.Add(GameVisuals.MakeDisc("Pastille auto " + autoDiscs.Count, transform, autoMarkerRadius, Color.black, 3100));
        for (int i = 0; i < autoDiscs.Count; i++)
        {
            bool used = i < targets.Count && which != -2;
            autoDiscs[i].SetActive(used);
            if (!used) continue;
            autoDiscs[i].transform.position = new Vector3(targets[i].x, 0.01f, targets[i].y);
            autoDiscs[i].GetComponent<MeshRenderer>().sharedMaterial.color = i == which ? Color.white : Color.black;
        }
    }

    /// Cherche la plus grande tache qui est devenue nettement plus claire entre deux photos.
    bool FindChange(Color32[] before, Color32[] after, out Vector2 uv)
    {
        uv = Vector2.zero;
        if (before == null || after == null || before.Length != after.Length) return false;
        int w = cam.width, h = cam.height, s = Mathf.Max(1, step), gw = w / s, gh = h / s;
        var diff = new int[gw * gh];
        int max = 0;
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                Color32 a = before[(gy * s) * w + gx * s], b = after[(gy * s) * w + gx * s];
                int d = (b.r + b.g + b.b) - (a.r + a.g + a.b);
                diff[gy * gw + gx] = d;
                if (d > max) max = d;
            }
        if (max < 60) return false; // rien n'a vraiment changé : pastille hors de l'image
        int threshold = Mathf.Max(45, max / 2);

        var seen = new bool[gw * gh];
        var stack = new Stack<int>();
        int bestSize = 0; float bestX = 0, bestY = 0;
        for (int start = 0; start < diff.Length; start++)
        {
            if (seen[start] || diff[start] < threshold) continue;
            int size = 0; float sx = 0, sy = 0;
            stack.Push(start); seen[start] = true;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int x = i % gw, y = i / gw;
                size++; sx += x; sy += y;
                if (x > 0) Push(i - 1);
                if (x < gw - 1) Push(i + 1);
                if (y > 0) Push(i - gw);
                if (y < gh - 1) Push(i + gw);
            }
            if (size > bestSize) { bestSize = size; bestX = sx / size; bestY = sy / size; }
        }
        void Push(int j) { if (!seen[j] && diff[j] >= threshold) { seen[j] = true; stack.Push(j); } }

        if (bestSize < 6) return false;
        uv = new Vector2((bestX + 0.5f) / gw, (bestY + 0.5f) / gh);
        return true;
    }

    // -------------------------------------------------------------------------------------
    // Images
    // -------------------------------------------------------------------------------------

    bool GrabFrame()
    {
        if (cam == null || cam.width < 32) return false; // pas encore démarrée
        int n = cam.width * cam.height;
        if (pixels == null || pixels.Length != n) pixels = new Color32[n];
        cam.GetPixels32(pixels);
        return true;
    }

    /// Photo figée prise AVANT d'afficher la vue webcam sur le projecteur.
    void TakeSnapshot()
    {
        if (!GrabFrame()) return;
        if (snapshot == null || snapshot.width != cam.width || snapshot.height != cam.height)
            snapshot = new Texture2D(cam.width, cam.height, TextureFormat.RGBA32, false);
        snapshot.SetPixels32(pixels);
        snapshot.Apply(false);
        AnalyseBuffer();
    }

    /// B : la photo actuelle (sans la pièce) devient le fond.
    void LearnBackground()
    {
        if (pixels == null) return;
        background = (Color32[])pixels.Clone();
        BuildIgnore();
        SaveBackground();
        AnalyseBuffer();
        info = "Fond enregistré.";
    }

    bool Matches(Color32 c)
    {
        Color.RGBToHSV(c, out float hh, out float ss, out float vv);
        float dh = Mathf.Abs(hh - targetHue);
        dh = Mathf.Min(dh, 1f - dh); // la teinte fait le tour : 0.98 est proche de 0.02
        return dh < hueTolerance && ss > minSaturation && vv > minValue;
    }

    /// Cases à ignorer = cases qui ont DÉJÀ la couleur de la pièce sur le fond (élargies).
    void BuildIgnore()
    {
        ignore = null;
        if (background == null || cam == null || background.Length != cam.width * cam.height) return;
        int w = cam.width, s = Mathf.Max(1, step), gw = cam.width / s, gh = cam.height / s;
        var bg = new bool[gw * gh];
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
                bg[gy * gw + gx] = Matches(background[(gy * s) * w + gx * s]);
        ignore = new bool[gw * gh];
        int g = Mathf.Max(0, backgroundGrow);
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                if (!bg[gy * gw + gx]) continue;
                for (int dy = -g; dy <= g; dy++)
                    for (int dx = -g; dx <= g; dx++)
                    {
                        int x = gx + dx, y = gy + dy;
                        if (x >= 0 && y >= 0 && x < gw && y < gh) ignore[y * gw + x] = true;
                    }
            }
    }

    // -------------------------------------------------------------------------------------
    // Analyse de l'image rangée dans "pixels"
    // -------------------------------------------------------------------------------------

    void AnalyseBuffer()
    {
        if (cam == null || pixels == null || pixels.Length != cam.width * cam.height) return;
        int w = cam.width, h = cam.height;
        int s = Mathf.Max(1, step);
        int gw = w / s, gh = h / s;

        if (maskTex == null || maskTex.width != gw || maskTex.height != gh)
        {
            maskTex = new Texture2D(gw, gh, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            maskPixels = new Color32[gw * gh];
        }
        if (imageToMap != null && (insideSocle == null || insideSocle.Length != gw * gh)) BuildInsideSocle(gw, gh);
        if (ignore != null && ignore.Length != gw * gh) ignore = null;

        // Détection par LOGIQUE FLOUE (GodzillaDetectorFuzzy.cs) ; l'ancienne méthode à seuils
        // stricts ci-dessous reste disponible (useFuzzy = false).
        if (useFuzzy) { AnalyseFuzzy(w, s, gw, gh); return; }

        // 1-2. Masque : bonne couleur, pas déjà dans le fond, dans le socle,
        //      ET nettement différent de la photo du fond (soustraction de fond) : une zone qui
        //      paraît « un peu bleue » à cause de la lumière (le parc blanc) ne change pas entre le
        //      fond et maintenant, elle est donc ignorée ; la pièce, elle, change tout.
        bool useDiff = background != null && background.Length == pixels.Length && backgroundDiff > 0;
        var mask = new bool[gw * gh];
        statColor = statIgnored = statUnchanged = statKept = 0;
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                int gi = gy * gw + gx;
                int pi = (gy * s) * w + gx * s;
                Color32 c = pixels[pi];
                bool changed = true;
                if (useDiff)
                {
                    Color32 b = background[pi];
                    changed = Mathf.Abs(c.r - b.r) + Mathf.Abs(c.g - b.g) + Mathf.Abs(c.b - b.b) > backgroundDiff;
                }
                bool inside = insideSocle == null || insideSocle[gi];
                bool colour = inside && Matches(c);
                bool ignored = ignore != null && ignore[gi];
                bool ok = colour && !ignored && changed;
                if (colour)
                {
                    statColor++;
                    if (ignored) statIgnored++;
                    else if (!changed) statUnchanged++;
                    else statKept++;
                }
                mask[gi] = ok;
                maskPixels[gi] = ok ? new Color32(255, 0, 255, 220)
                               : (ignore != null && ignore[gi]) ? new Color32(0, 0, 0, 120) // fond ignoré : grisé
                               : new Color32(0, 0, 0, 0);
            }

        // 3. Plus grande tache de pixels voisins (remplissage par diffusion)
        //    Position retenue : le PIED de la tache (là où la pièce touche la carte), pas son
        //    centre. La webcam filme en biais : le centre d'un objet haut est dessiné plus loin
        //    sur la carte que l'endroit où il est posé. Le pied = les pixels les plus bas de la
        //    tache dans l'image (les plus hauts si la webcam est à l'envers).
        var seen = new bool[gw * gh];
        var stack = new Stack<int>();
        var blob = new List<int>();
        int bestSize = 0; float bestX = 0, bestY = 0;
        for (int start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start]) continue;
            blob.Clear();
            stack.Push(start); seen[start] = true;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                blob.Add(i);
                int x = i % gw, y = i / gw;
                if (x > 0) Visit(i - 1);
                if (x < gw - 1) Visit(i + 1);
                if (y > 0) Visit(i - gw);
                if (y < gh - 1) Visit(i + gw);
            }
            if (blob.Count <= bestSize) continue;
            bestSize = blob.Count;

            Vector2 bp = BlobPoint(blob, gw, gh);
            bestX = bp.x; bestY = bp.y;
        }
        void Visit(int j) { if (mask[j] && !seen[j]) { seen[j] = true; stack.Push(j); } }

        maskTex.SetPixels32(maskPixels);
        maskTex.Apply(false);
        lastMask = mask; lastGw = gw; lastStep = s;

        // 4. Image -> carte
        foundSize = bestSize;
        found = bestSize >= minBlobPixels;
        if (found)
        {
            foundUV = new Vector2((bestX + 0.5f) / gw, (bestY + 0.5f) / gh);
            if (imageToMap != null)
            {
                Vector2 m = ProjectionCalibrator.ApplyHomography(imageToMap, foundUV);
                foundMap = new Vector3(m.x, 0f, m.y);
            }
        }
    }

    /// Point de la tache qui donne la position de Godzilla (voir positionMode), en cases d'analyse.
    Vector2 BlobPoint(List<int> blob, int gw, int gh)
    {
        float sx = 0, sy = 0;
        int footY = rotateDisplay180 ? int.MinValue : int.MaxValue;
        foreach (int i in blob)
        {
            int y = i / gw;
            sx += i % gw; sy += y;
            footY = rotateDisplay180 ? Mathf.Max(footY, y) : Mathf.Min(footY, y);
        }
        if (positionMode == PositionMode.PiedEnBas)
        {
            // Moyenne des quelques lignes du bas de la tache (une seule ligne = trop de bruit)
            float fx = 0, fy = 0; int n = 0;
            foreach (int i in blob)
            {
                int y = i / gw;
                if (Mathf.Abs(y - footY) < footRows) { fx += i % gw; fy += y; n++; }
            }
            return new Vector2(fx / n, fy / n);
        }
        else if (positionMode == PositionMode.PiedVersCentre)
        {
            // Webcam au-dessus : un objet haut est « couché » vers l'extérieur de l'image,
            // son pied est la partie de la tache la plus proche du centre de l'image.
            float cx = gw * 0.5f, cy = gh * 0.5f;
            var d = new List<float>(blob.Count);
            foreach (int i in blob) { float dx = i % gw - cx, dy = i / gw - cy; d.Add(dx * dx + dy * dy); }
            var sorted = new List<float>(d); sorted.Sort();
            float limit = sorted[Mathf.Clamp(Mathf.RoundToInt(sorted.Count * 0.15f), 0, sorted.Count - 1)];
            float fx = 0, fy = 0; int n = 0;
            for (int k = 0; k < blob.Count; k++)
                if (d[k] <= limit) { fx += blob[k] % gw; fy += blob[k] / gw; n++; }
            return new Vector2(fx / n, fy / n);
        }
        return new Vector2(sx / blob.Count, sy / blob.Count);
    }

    /// Pour chaque case d'analyse : son point sur la carte est-il dans le socle ?
    void BuildInsideSocle(int gw, int gh)
    {
        insideSocle = new bool[gw * gh];
        Vector3 a = Corner(0), b = Corner(2);
        float minX = Mathf.Min(a.x, b.x) - socleMargin, maxX = Mathf.Max(a.x, b.x) + socleMargin;
        float minZ = Mathf.Min(a.z, b.z) - socleMargin, maxZ = Mathf.Max(a.z, b.z) + socleMargin;
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                Vector2 m = ProjectionCalibrator.ApplyHomography(imageToMap, new Vector2((gx + 0.5f) / gw, (gy + 0.5f) / gh));
                insideSocle[gy * gw + gx] = m.x >= minX && m.x <= maxX && m.y >= minZ && m.y <= maxZ;
            }
    }

    /// T : moyenne de la couleur autour du clic -> teinte de référence.
    void LearnColor(Vector2 uv)
    {
        if (cam == null || pixels == null) return;
        int w = cam.width, h = cam.height;
        int cx = Mathf.RoundToInt(uv.x * w), cy = Mathf.RoundToInt(uv.y * h);
        float r = 0, g = 0, b = 0; int n = 0;
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                Color32 c = pixels[y * w + x];
                r += c.r; g += c.g; b += c.b; n++;
            }
        if (n == 0) return;
        Color.RGBToHSV(new Color(r / n / 255f, g / n / 255f, b / n / 255f), out float hh, out float ss, out float vv);
        targetHue = hh;
        baseHue = hh; // nouvelle référence pour l'apprentissage en ligne
        minSaturation = Mathf.Clamp(ss * 0.5f, 0.15f, 0.6f);
        minValue = Mathf.Clamp(vv * 0.4f, 0.08f, 0.5f);
        info = $"Couleur apprise (teinte {hh:F2}, saturation {ss:F2}).";
        Debug.Log("Godzilla : " + info);
    }

    // -------------------------------------------------------------------------------------
    // Affichage
    // -------------------------------------------------------------------------------------

    Vector2 MouseToUV()
    {
        Vector2 uv = new Vector2(Input.mousePosition.x / Screen.width, Input.mousePosition.y / Screen.height);
        return rotateDisplay180 ? Vector2.one - uv : uv;
    }

    Vector2 UVToGui(Vector2 uv)
    {
        if (rotateDisplay180) uv = Vector2.one - uv;
        return new Vector2(uv.x * Screen.width, (1f - uv.y) * Screen.height);
    }

    void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            style.normal.textColor = Color.white;
        }

        // Calibration automatique : seulement le compte à rebours (rien pendant les photos)
        if (view == View.Auto)
        {
            if (autoMsg != "")
            {
                var big = new GUIStyle(style) { fontSize = 48 };
                GUI.color = Color.white;
                GUI.Box(new Rect(Screen.width * 0.2f, Screen.height * 0.3f, Screen.width * 0.6f, Screen.height * 0.4f), autoMsg, big);
            }
            return;
        }
        if (view == View.Hidden)
        {
            if (Time.unscaledTime < toastUntil)
            {
                GUI.color = Color.white;
                GUI.Box(new Rect(Screen.width * 0.25f, Screen.height * 0.4f, Screen.width * 0.5f, 110), toast, style);
            }
            return;
        }
        // Pendant l'affichage des pastilles on ne dessine RIEN : la photo doit montrer la carte.
        if (view == View.ShowingMarkers || cam == null) return;

        var full = new Rect(0, 0, Screen.width, Screen.height);
        var tc = rotateDisplay180 ? new Rect(1, 1, -1, -1) : new Rect(0, 0, 1, 1);
        GUI.color = Color.white;
        GUI.DrawTextureWithTexCoords(full, snapshot != null ? (Texture)snapshot : cam?.texture, tc);
        if (maskTex != null && view != View.ClickMarkers) GUI.DrawTextureWithTexCoords(full, maskTex, tc);

        // Pastilles déjà cliquées
        for (int i = 0; i < markerUV.Count; i++)
        {
            Vector2 g = UVToGui(markerUV[i]);
            GUI.color = Color.black;   GUI.DrawTexture(new Rect(g.x - 10, g.y - 10, 20, 20), pixel);
            GUI.color = colors[i % 4]; GUI.DrawTexture(new Rect(g.x - 7, g.y - 7, 14, 14), pixel);
        }

        // Pièce trouvée
        if (found && view != View.ClickMarkers)
        {
            Vector2 g = UVToGui(foundUV);
            GUI.color = Color.green;
            GUI.DrawTexture(new Rect(g.x - 25, g.y - 2, 50, 4), pixel);
            GUI.DrawTexture(new Rect(g.x - 2, g.y - 25, 4, 50), pixel);
        }

        string msg;
        switch (view)
        {
            case View.ClickMarkers: msg = $"Clique la pastille {names[clickIndex]} ({clickIndex + 1}/4)"; break;
            case View.ClickColor: msg = "AVEC la pièce : clique dessus pour apprendre sa couleur"; break;
            default:
                msg = "PHOTO WEBCAM — K : calibration auto   M : repérage à la main   B : fond (SANS la pièce)   T : couleur (AVEC la pièce)   V : fermer\n" +
                      (haveMarkers ? "Repérage OK" : "Repérage à faire (K)") + "   |   " +
                      (background != null ? "Fond OK" : "Fond à faire (B)") + "   |   " +
                      (found ? $"Pièce vue ({foundSize} px)" : "Pièce non trouvée") +
                      (info != "" ? "   |   " + info : "");
                break;
        }
        GUI.color = Color.white;
        GUI.Box(new Rect(10, 10, Screen.width - 20, 80), msg, style);
    }

    // -------------------------------------------------------------------------------------
    // Sauvegarde (même dossier que la calibration du projecteur)
    // -------------------------------------------------------------------------------------

    static string FilePath => System.IO.Path.Combine(Application.persistentDataPath, "calibration_webcam.txt");
    static string BackgroundPath => System.IO.Path.Combine(Application.persistentDataPath, "fond_webcam.png");
    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    static string F(float f) => f.ToString("R", Inv);

    void Save()
    {
        var sb = new System.Text.StringBuilder();
        if (haveMarkers)
            for (int i = 0; i < markerUV.Count; i++)
                sb.AppendLine($"m{i}={F(markerUV[i].x)};{F(markerUV[i].y)};{F(markerMap[i].x)};{F(markerMap[i].y)}");
        sb.AppendLine("hue=" + F(baseHue >= 0f ? baseHue : targetHue)); // teinte de référence (pas la dérive apprise en jeu)
        sb.AppendLine("sat=" + F(minSaturation));
        sb.AppendLine("val=" + F(minValue));
        try { System.IO.File.WriteAllText(FilePath, sb.ToString()); Debug.Log("Réglage webcam sauvegardé : " + FilePath); }
        catch (System.Exception e) { Debug.LogWarning("Impossible de sauvegarder le réglage webcam : " + e.Message); }
    }

    void SaveBackground()
    {
        if (background == null || cam == null) return;
        var tex = new Texture2D(cam.width, cam.height, TextureFormat.RGBA32, false);
        tex.SetPixels32(background);
        tex.Apply(false);
        try { System.IO.File.WriteAllBytes(BackgroundPath, tex.EncodeToPNG()); }
        catch (System.Exception e) { Debug.LogWarning("Impossible de sauvegarder le fond : " + e.Message); }
        Destroy(tex);
    }

    void Load()
    {
        if (System.IO.File.Exists(FilePath))
        {
            markerUV.Clear(); markerMap.Clear();
            foreach (var line in System.IO.File.ReadAllLines(FilePath))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq), val = line.Substring(eq + 1);
                if (key.Length >= 2 && key[0] == 'm' && int.TryParse(key.Substring(1), out _))
                {
                    var p = val.Split(';');
                    if (p.Length == 4 &&
                        float.TryParse(p[0], System.Globalization.NumberStyles.Float, Inv, out float u) &&
                        float.TryParse(p[1], System.Globalization.NumberStyles.Float, Inv, out float v) &&
                        float.TryParse(p[2], System.Globalization.NumberStyles.Float, Inv, out float x) &&
                        float.TryParse(p[3], System.Globalization.NumberStyles.Float, Inv, out float z))
                    { markerUV.Add(new Vector2(u, v)); markerMap.Add(new Vector2(x, z)); }
                }
                else if (float.TryParse(val, System.Globalization.NumberStyles.Float, Inv, out float f))
                {
                    if (key == "hue") targetHue = f;
                    else if (key == "sat") minSaturation = f;
                    else if (key == "val") minValue = f;
                }
            }
            ComputeHomography();
            Debug.Log("Réglage webcam chargé depuis : " + FilePath);
        }

        if (System.IO.File.Exists(BackgroundPath))
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (tex.LoadImage(System.IO.File.ReadAllBytes(BackgroundPath)))
            {
                background = tex.GetPixels32();
                // "ignore" sera calculé dès que la webcam aura démarré (taille connue)
            }
            Destroy(tex);
        }
    }

    void LateUpdate()
    {
        if (cam != null && cam.didUpdateThisFrame) { framesSeen++; lastFrameTime = Time.unscaledTime; }
        // Chien de garde : plus d'image depuis 3 s (webcam débranchée, ffmpeg arrêté...) -> on la relance.
        if (cam != null && lastFrameTime > 0f && Time.unscaledTime - lastFrameTime > 3f)
        {
            Debug.LogWarning($"Webcam muette depuis 3 s : redémarrage ({framesSeen} images reçues).");
            cam.Stop();
            cam.Play();
            lastFrameTime = Time.unscaledTime;
        }
        // Le fond chargé depuis le fichier ne peut être préparé qu'une fois la webcam démarrée.
        if (ignore == null && background != null && cam != null && cam.width >= 32 &&
            background.Length == cam.width * cam.height)
            BuildIgnore();
    }
}
