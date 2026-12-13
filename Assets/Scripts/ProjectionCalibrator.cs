 using UnityEngine;

/// Calibration projecteur -> maquette physique.
///
/// PRINCIPE (à lire une fois) :
///  1. La caméra Unity est en PERSPECTIVE et placée là où se trouve l'OBJECTIF du vrai
///     projecteur (champs "Position Projecteur" ci-dessous). C'est ce qui donne la bonne
///     parallaxe aux bâtiments : un sommet haut est décalé exactement comme le fait la
///     lumière du vrai projecteur.
///  2. Par-dessus, une homographie calculée sur les 4 coins du socle (croix de couleur)
///     corrige finement l'image au niveau du sol.
///     Une homographie ne change PAS le point d'où part la lumière (le centre de la caméra) :
///     elle corrige seulement l'orientation, le zoom (FOV) et le décalage d'objectif du
///     projecteur. La parallaxe des bâtiments reste donc correcte… à condition que la
///     POSITION de la caméra soit juste. Conséquence pratique :
///       - Rotation et FOV n'ont besoin d'être qu'à peu près bons (l'homographie finit le travail).
///       - La POSITION est le seul réglage qui fait bouger les toits des bâtiments.
///
/// Touches (mode calibration) :
///  C : entrer / sortir du mode calibration (sauvegarde en sortant)
///  --- Sous-mode COINS (par défaut) : cale le SOL ---
///  1,2,3,4 : choisir le coin (Rouge, Vert, Bleu, Jaune) — Tab : coin suivant
///  Flèches : déplacer (Shift = rapide, Ctrl = fin) — Clic : placer sous la souris
///  R : remettre les coins à zéro
///  --- Sous-mode PROJECTEUR (touche P) : cale les TOITS ---
///  Flèches : déplacer la caméra à l'horizontale (Shift = rapide, Ctrl = fin)
///  Page Haut / Page Bas : monter / descendre la caméra
///  R : revenir aux valeurs de position/rotation/FOV de l'Inspector
///  --- Dans les deux sous-modes ---
///  E : calculer AUTOMATIQUEMENT la position du projecteur à partir des 4 coins
///  Entrée : valider et sauvegarder
///
/// Procédure rapide si le projecteur a bougé :
///  - Avec la webcam : touche A -> tout est calculé (coins + position du projecteur).
///  - À la main : C -> caler les 4 croix sur les coins du socle -> E -> Entrée.
///  Si les toits sont encore un peu décalés : C -> P -> flèches / PageHaut-Bas -> Entrée.
[RequireComponent(typeof(Camera))]
public class ProjectionCalibrator : MonoBehaviour
{
    [Header("Coins du socle (calage du sol)")]
    [Tooltip("4 objets vides sur la carte 3D, dans l'ordre : Rouge, Vert, Bleu, Jaune")]
    public Transform[] worldCorners = new Transform[4];

    public Color[] cornerColors = { Color.red, Color.green, Color.blue, Color.yellow };

    // ------------------------------------------------------------------------------------
    // Pose du projecteur = pose de la caméra Unity.
    // IMPORTANT : modifie CES champs, pas le Transform de la Main Camera (le script l'écrase).
    // Unités = unités Unity de la carte. Ici le socle fait ~2 unités de large (coins entre
    // x=-0.57 et x=1.47). Pour convertir une mesure réelle :
    //     valeur Unity = mesure réelle × (2 / largeur réelle du socle)
    // Ex. : socle de 1 m de large, objectif à 1,50 m au-dessus de la table -> Y ≈ 3.
    // Si une sauvegarde existe (PlayerPrefs), elle remplace ces valeurs au lancement,
    // SAUF si tu as modifié ces champs depuis cette sauvegarde (alors ce sont eux qui gagnent).
    // En mode Play, les champs affichent les valeurs réellement utilisées.
    // ------------------------------------------------------------------------------------
    [Header("Projecteur (caméra en perspective)")]
    [Tooltip("Position de l'OBJECTIF du projecteur. Y = hauteur au-dessus de la table (unités Unity). " +
             "C'est le réglage qui corrige le décalage des bâtiments.")]
    [SerializeField] Vector3 projectorPosition = new Vector3(1.27f, 3f, 1.86f);

    [Tooltip("Orientation (angles en degrés). X = 90 : regarde pile vers le bas ; X = 75 : légèrement incliné. " +
             "Y = -90 garde la même orientation d'image qu'avant. N'a besoin que d'être approximatif.")]
    [SerializeField] Vector3 projectorRotation = new Vector3(75f, -90f, 0f);

    [Tooltip("Champ de vision VERTICAL en degrés. Il faut juste que toute la maquette soit visible ; " +
             "l'homographie fait le réglage fin.")]
    [Range(5f, 120f)]
    [SerializeField] float projectorFieldOfView = 40f;

    // ------------------------------------------------------------------------------------
    // Estimation AUTOMATIQUE de la position du projecteur à partir des 4 coins calés.
    // Le script déduit d'où vient la lumière en analysant la déformation du socle dans
    // l'image (méthode de Zhang). Lancée automatiquement après la calibration webcam (A),
    // ou à la main avec la touche E en mode calibration.
    // ------------------------------------------------------------------------------------
    [Header("Estimation automatique de la position")]
    [Tooltip("Après une calibration webcam, calcule tout seul la position du projecteur")]
    public bool autoEstimateAfterWebcam = true;

    [Tooltip("En mode calibration : calcule la position du projecteur à partir des 4 coins actuels")]
    public KeyCode estimateKey = KeyCode.E;

    [Tooltip("Ratio de projection approximatif du projecteur (distance ÷ largeur de l'image). " +
             "Les BenQ de salon sont autour de 1.5. Ne sert que si le calcul hésite.")]
    [Range(0.3f, 3f)]
    public float throwRatioHint = 1.5f;

    [Header("Contrôles")]
    [Tooltip("Démarre en mode manuel (laisser décoché si on utilise la webcam)")]
    public bool calibrateOnStart = false;

    public KeyCode calibrationKey = KeyCode.C;
    [Tooltip("Dans le mode calibration : bascule entre réglage des COINS et réglage du PROJECTEUR")]
    public KeyCode projectorModeKey = KeyCode.P;
    public float arrowSpeedPixels = 80f;
    [Tooltip("Vitesse de déplacement de la caméra en sous-mode PROJECTEUR (unités Unity / seconde)")]
    public float cameraMoveSpeed = 0.3f;
    public int crossSize = 40;

    Camera cam;
    Matrix4x4 baseProjection;
    readonly Vector2[] targets = new Vector2[4]; // positions écran (0..1), origine en bas à gauche
    bool calibrating;
    bool projectorMode; // false = sous-mode COINS, true = sous-mode PROJECTEUR
    int selected;
    Texture2D pixel;
    GUIStyle labelStyle;

    // Valeurs de l'Inspector au lancement, pour pouvoir y revenir (touche R en mode PROJECTEUR)
    Vector3 inspectorPosition, inspectorRotation;
    float inspectorFieldOfView;

    const string PrefKey = "ProjCalib_";
    static readonly string[] names = { "ROUGE", "VERT", "BLEU", "JAUNE" };

    void Start()
    {
        cam = GetComponent<Camera>();

        inspectorPosition = projectorPosition;
        inspectorRotation = projectorRotation;
        inspectorFieldOfView = projectorFieldOfView;

        // Si un fichier de calibration existe, il est la référence : on le recopie dans les
        // PlayerPrefs avant de les lire. Ainsi l'éditeur ET le Build retrouvent le même calage.
        ImportFromFile();

        // La pose sauvegardée (si elle existe) remplace celle de l'Inspector,
        // puis on l'applique AVANT de calculer quoi que ce soit sur les coins.
        LoadCameraPose();
        ApplyCameraPose();

        pixel = new Texture2D(1, 1);
        pixel.SetPixel(0, 0, Color.white);
        pixel.Apply();

        // Les cibles = où les coins PHYSIQUES apparaissent dans l'image du projecteur.
        // Elles ne dépendent pas de la caméra Unity : une ancienne sauvegarde reste valable.
        if (!Load()) ResetTargets();
        else if (!IsGoodQuad(targets, 0.02f))
        {
            // Sauvegarde abîmée (ex. : calibration webcam ratée) : on remet les croix dans l'écran.
            Debug.LogWarning("Coins sauvegardés incohérents : croix remises à zéro. Recale-les (touche C).");
            ResetTargets();
        }
        calibrating = calibrateOnStart;
    }

    /// Dans l'éditeur (hors Play) : applique tout de suite les champs à la caméra,
    /// pour voir le résultat dans la vue Scene quand on change une valeur.
    void OnValidate()
    {
#if UNITY_EDITOR
        if (Application.isPlaying) return;
        // Unity n'aime pas qu'on modifie le Transform pendant OnValidate : on le fait juste après.
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null || Application.isPlaying) return; // objet supprimé entre-temps
            if (cam == null) cam = GetComponent<Camera>();
            ApplyCameraPose();
        };
#endif
    }

    /// Recopie position / rotation / FOV des champs vers la caméra et force la perspective.
    void ApplyCameraPose()
    {
        if (cam == null) return;
        cam.orthographic = false; // un projecteur = un cône de lumière = perspective
        cam.fieldOfView = projectorFieldOfView;
        transform.SetPositionAndRotation(projectorPosition, Quaternion.Euler(projectorRotation));
    }

    void Update()
    {
        if (Input.GetKeyDown(calibrationKey))
        {
            calibrating = !calibrating;
            if (!calibrating) Save();
        }
        if (!calibrating) return;

        if (Input.GetKeyDown(projectorModeKey)) projectorMode = !projectorMode;
        if (Input.GetKeyDown(estimateKey)) EstimateProjectorPosition();

        float speedFactor = 1f;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) speedFactor *= 5f;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) speedFactor *= 0.15f;

        Vector2 dir = Vector2.zero;
        if (Input.GetKey(KeyCode.LeftArrow)) dir.x -= 1;
        if (Input.GetKey(KeyCode.RightArrow)) dir.x += 1;
        if (Input.GetKey(KeyCode.DownArrow)) dir.y -= 1;
        if (Input.GetKey(KeyCode.UpArrow)) dir.y += 1;

        if (projectorMode) UpdateProjectorMode(dir, speedFactor);
        else UpdateCornerMode(dir, speedFactor);

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            calibrating = false;
            Save();
        }
    }

    /// Sous-mode COINS : on déplace les croix de couleur (calage du sol).
    void UpdateCornerMode(Vector2 dir, float speedFactor)
    {
        for (int i = 0; i < 4; i++)
            if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) selected = i;
        if (Input.GetKeyDown(KeyCode.Tab)) selected = (selected + 1) % 4;
        if (Input.GetKeyDown(KeyCode.R)) ResetTargets();

        Vector2 deltaPx = dir * arrowSpeedPixels * speedFactor * Time.unscaledDeltaTime;
        targets[selected] += new Vector2(deltaPx.x / Screen.width, deltaPx.y / Screen.height);

        if (Input.GetMouseButton(0))
        {
            Vector3 m = Input.mousePosition;
            targets[selected] = new Vector2(m.x / Screen.width, m.y / Screen.height);
        }
    }

    /// Sous-mode PROJECTEUR : on déplace la caméra. Le sol reste calé (les 4 coins sont
    /// verrouillés par l'homographie), seuls les sommets des bâtiments bougent.
    void UpdateProjectorMode(Vector2 dir, float speedFactor)
    {
        if (Input.GetKeyDown(KeyCode.R))
        {
            projectorPosition = inspectorPosition;
            projectorRotation = inspectorRotation;
            projectorFieldOfView = inspectorFieldOfView;
        }

        // Les flèches suivent les directions de l'IMAGE (droite/haut de l'écran),
        // ramenées à l'horizontale pour ne pas changer la hauteur par erreur.
        Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
        Vector3 up = Vector3.ProjectOnPlane(transform.up, Vector3.up);
        up = up.sqrMagnitude > 1e-4f ? up.normalized : Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;

        float height = 0f;
        if (Input.GetKey(KeyCode.PageUp)) height += 1f;
        if (Input.GetKey(KeyCode.PageDown)) height -= 1f;

        Vector3 move = right * dir.x + up * dir.y + Vector3.up * height;
        projectorPosition += move * cameraMoveSpeed * speedFactor * Time.unscaledDeltaTime;
    }

    void LateUpdate()
    {
        // Les champs sont la référence : on les applique chaque image, ce qui permet aussi
        // de les modifier en direct dans l'Inspector pendant le mode Play.
        ApplyCameraPose();
        ApplyWarp();
    }

    void ApplyWarp()
    {
        // Projection "normale" de la caméra (perspective, sans correction), recalculée à chaque
        // image car le FOV ou la taille de la fenêtre peuvent changer.
        cam.ResetProjectionMatrix();
        baseProjection = cam.projectionMatrix;

        if (!CornersOk()) return;

        Matrix4x4 vp = baseProjection * cam.worldToCameraMatrix;
        var src = new Vector2[4];
        var dst = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            Vector3 p = worldCorners[i].position;
            Vector4 c = vp * new Vector4(p.x, p.y, p.z, 1f);
            if (c.w <= 0f) return; // coin derrière la caméra : pose du projecteur aberrante
            src[i] = new Vector2(c.x / c.w, c.y / c.w);
            dst[i] = targets[i] * 2f - Vector2.one;
        }

        double[] h = SolveHomography(src, dst);
        if (h == null) return;

        // L'homographie agit sur l'image 2D APRÈS la projection perspective (H * P).
        // Elle ne touche pas à la ligne de profondeur (m22/m23), et surtout elle ne déplace pas
        // le centre de la caméra : la parallaxe 3D calculée par la perspective est conservée.
        // Elle ne "ré-aplatit" donc pas le rendu, contrairement à l'ancienne caméra orthographique.
        Matrix4x4 H = Matrix4x4.identity;
        H.m00 = (float)h[0]; H.m01 = (float)h[1]; H.m02 = 0; H.m03 = (float)h[2];
        H.m10 = (float)h[3]; H.m11 = (float)h[4]; H.m12 = 0; H.m13 = (float)h[5];
        H.m20 = 0; H.m21 = 0; H.m22 = 1; H.m23 = 0;
        H.m30 = (float)h[6]; H.m31 = (float)h[7]; H.m32 = 0; H.m33 = 1;

        cam.projectionMatrix = H * baseProjection;
    }

    /// Homographie qui envoie src[i] -> dst[i] (4 correspondances, h22 = 1).
    public static double[] SolveHomography(Vector2[] src, Vector2[] dst)
    {
        var A = new double[8, 9];
        for (int i = 0; i < 4; i++)
        {
            double x = src[i].x, y = src[i].y, u = dst[i].x, v = dst[i].y;
            int r = 2 * i;
            A[r, 0] = x; A[r, 1] = y; A[r, 2] = 1; A[r, 3] = 0; A[r, 4] = 0; A[r, 5] = 0;
            A[r, 6] = -u * x; A[r, 7] = -u * y; A[r, 8] = u;
            A[r + 1, 0] = 0; A[r + 1, 1] = 0; A[r + 1, 2] = 0; A[r + 1, 3] = x; A[r + 1, 4] = y; A[r + 1, 5] = 1;
            A[r + 1, 6] = -v * x; A[r + 1, 7] = -v * y; A[r + 1, 8] = v;
        }

        for (int col = 0; col < 8; col++)
        {
            int pivot = col;
            for (int r = col + 1; r < 8; r++)
                if (System.Math.Abs(A[r, col]) > System.Math.Abs(A[pivot, col])) pivot = r;
            if (System.Math.Abs(A[pivot, col]) < 1e-12) return null;
            if (pivot != col)
                for (int k = 0; k < 9; k++) { double t = A[col, k]; A[col, k] = A[pivot, k]; A[pivot, k] = t; }

            for (int r = 0; r < 8; r++)
            {
                if (r == col) continue;
                double f = A[r, col] / A[col, col];
                for (int k = col; k < 9; k++) A[r, k] -= f * A[col, k];
            }
        }

        var h = new double[8];
        for (int i = 0; i < 8; i++) h[i] = A[i, 8] / A[i, i];
        return h;
    }

    /// Applique une homographie (8 coefficients, h22 = 1) à un point.
    public static Vector2 ApplyHomography(double[] h, Vector2 p)
    {
        double w = h[6] * p.x + h[7] * p.y + 1.0;
        return new Vector2((float)((h[0] * p.x + h[1] * p.y + h[2]) / w),
                           (float)((h[3] * p.x + h[4] * p.y + h[5]) / w));
    }

    bool CornersOk()
    {
        if (worldCorners == null || worldCorners.Length != 4) return false;
        foreach (var t in worldCorners) if (t == null) return false;
        return true;
    }

    /// Place les croix là où la caméra Unity (sans correction) voit les coins.
    void ResetTargets()
    {
        if (!CornersOk()) return;
        cam.ResetProjectionMatrix();
        baseProjection = cam.projectionMatrix;
        Matrix4x4 vp = baseProjection * cam.worldToCameraMatrix;
        for (int i = 0; i < 4; i++)
        {
            Vector3 p = worldCorners[i].position;
            Vector4 c = vp * new Vector4(p.x, p.y, p.z, 1f);
            targets[i] = new Vector2((c.x / c.w + 1f) * 0.5f, (c.y / c.w + 1f) * 0.5f);
        }

        // Si des croix tombent hors de l'écran (caméra mal placée), on ramène l'ensemble
        // dans la zone 15 %–85 % de l'écran en gardant la forme et l'ordre des couleurs.
        Vector2 min = targets[0], max = targets[0];
        foreach (var t in targets) { min = Vector2.Min(min, t); max = Vector2.Max(max, t); }
        bool offScreen = min.x < 0.02f || min.y < 0.02f || max.x > 0.98f || max.y > 0.98f;
        if (offScreen || !IsGoodQuad(targets, 0.02f))
        {
            Vector2 size = Vector2.Max(max - min, new Vector2(1e-3f, 1e-3f));
            for (int i = 0; i < 4; i++)
            {
                Vector2 n = targets[i] - min;
                targets[i] = new Vector2(0.15f + 0.7f * n.x / size.x, 0.15f + 0.7f * n.y / size.y);
            }
            if (!IsGoodQuad(targets, 0.02f)) // dernier recours : un rectangle simple
            {
                targets[0] = new Vector2(0.15f, 0.15f); targets[1] = new Vector2(0.85f, 0.15f);
                targets[2] = new Vector2(0.85f, 0.85f); targets[3] = new Vector2(0.15f, 0.85f);
            }
        }
    }

    /// Vérifie que 4 points forment un vrai quadrilatère : points bien séparés (au moins
    /// minDist, en fraction d'écran), dans l'ordre du tour, sans croisement, et pas trop
    /// loin de l'écran. Sert à refuser une calibration ratée au lieu de la sauvegarder.
    public static bool IsGoodQuad(Vector2[] pts, float minDist)
    {
        if (pts == null || pts.Length != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            if (float.IsNaN(pts[i].x) || float.IsNaN(pts[i].y)) return false;
            if (pts[i].x < -0.5f || pts[i].x > 1.5f || pts[i].y < -0.5f || pts[i].y > 1.5f) return false;
            for (int j = i + 1; j < 4; j++)
                if (Vector2.Distance(pts[i], pts[j]) < minDist) return false;
        }
        // Convexe : les 4 virages tournent tous dans le même sens.
        int sign = 0;
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = pts[(i + 1) % 4] - pts[i], b = pts[(i + 2) % 4] - pts[(i + 1) % 4];
            float cross = a.x * b.y - a.y * b.x;
            int s = cross > 0 ? 1 : -1;
            if (sign == 0) sign = s;
            else if (s != sign) return false;
        }
        return true;
    }

    void Save()
    {
        for (int i = 0; i < 4; i++)
        {
            PlayerPrefs.SetFloat(PrefKey + i + "x", targets[i].x);
            PlayerPrefs.SetFloat(PrefKey + i + "y", targets[i].y);
        }
        SaveVector(PrefKey + "camPos", projectorPosition);
        SaveVector(PrefKey + "camRot", projectorRotation);
        PlayerPrefs.SetFloat(PrefKey + "camFov", projectorFieldOfView);
        // On retient aussi les valeurs de l'Inspector du moment, pour détecter au prochain
        // lancement si quelqu'un les a modifiées entre-temps (voir LoadCameraPose).
        SaveVector(PrefKey + "inspPos", inspectorPosition);
        SaveVector(PrefKey + "inspRot", inspectorRotation);
        PlayerPrefs.SetFloat(PrefKey + "inspFov", inspectorFieldOfView);
        PlayerPrefs.Save();
        ExportToFile();
        Debug.Log($"Calibration sauvegardée. Position projecteur = {projectorPosition:F3}, " +
                  $"rotation = {projectorRotation:F1}, FOV = {projectorFieldOfView:F1}");
    }

    bool Load()
    {
        if (!PlayerPrefs.HasKey(PrefKey + "0x")) return false;
        for (int i = 0; i < 4; i++)
            targets[i] = new Vector2(PlayerPrefs.GetFloat(PrefKey + i + "x"), PlayerPrefs.GetFloat(PrefKey + i + "y"));
        return true;
    }

    void LoadCameraPose()
    {
        if (!PlayerPrefs.HasKey(PrefKey + "camPos_x")) return; // pas encore de sauvegarde : on garde l'Inspector

        // Si les valeurs de l'Inspector ont été changées depuis la dernière sauvegarde,
        // c'est que tu veux les utiliser : elles gagnent sur la sauvegarde.
        if (PlayerPrefs.HasKey(PrefKey + "inspPos_x") &&
            (LoadVector(PrefKey + "inspPos") != projectorPosition ||
             LoadVector(PrefKey + "inspRot") != projectorRotation ||
             !Mathf.Approximately(PlayerPrefs.GetFloat(PrefKey + "inspFov"), projectorFieldOfView)))
        {
            Debug.Log("Valeurs de l'Inspector modifiées : elles sont utilisées à la place de la pose sauvegardée.");
            return;
        }

        projectorPosition = LoadVector(PrefKey + "camPos");
        projectorRotation = LoadVector(PrefKey + "camRot");
        projectorFieldOfView = PlayerPrefs.GetFloat(PrefKey + "camFov", projectorFieldOfView);
        Debug.Log("Pose du projecteur chargée depuis la sauvegarde (elle remplace les valeurs de l'Inspector). " +
                  "Pour repartir de l'Inspector : C, P, puis R, puis Entrée.");
    }

    static void SaveVector(string key, Vector3 v)
    {
        PlayerPrefs.SetFloat(key + "_x", v.x);
        PlayerPrefs.SetFloat(key + "_y", v.y);
        PlayerPrefs.SetFloat(key + "_z", v.z);
    }

    static Vector3 LoadVector(string key)
    {
        return new Vector3(PlayerPrefs.GetFloat(key + "_x"), PlayerPrefs.GetFloat(key + "_y"), PlayerPrefs.GetFloat(key + "_z"));
    }

    /// Clic droit sur le composant dans l'Inspector -> "Effacer la calibration sauvegardée".
    [ContextMenu("Effacer la calibration sauvegardée")]
    void ClearSavedCalibration()
    {
        for (int i = 0; i < 4; i++)
        {
            PlayerPrefs.DeleteKey(PrefKey + i + "x");
            PlayerPrefs.DeleteKey(PrefKey + i + "y");
        }
        foreach (var k in new[] { "camPos", "camRot", "inspPos", "inspRot" })
            foreach (var axis in new[] { "_x", "_y", "_z" })
                PlayerPrefs.DeleteKey(PrefKey + k + axis);
        PlayerPrefs.DeleteKey(PrefKey + "camFov");
        PlayerPrefs.DeleteKey(PrefKey + "inspFov");
        PlayerPrefs.Save();
        if (System.IO.File.Exists(CalibrationFilePath)) System.IO.File.Delete(CalibrationFilePath);
        Debug.Log("Calibration sauvegardée effacée.");
    }

    // -------------------------------------------------------------------------------------
    // Fichier de calibration (partagé entre l'éditeur et le Build)
    // -------------------------------------------------------------------------------------
    // Les PlayerPrefs de l'éditeur et ceux du Build sont rangés à deux endroits différents
    // du registre : un calage fait dans l'un n'existait pas dans l'autre. Le dossier
    // Application.persistentDataPath, lui, est le MÊME pour les deux (sur un même PC).
    // On y écrit donc un petit fichier texte "clé=valeur" à chaque sauvegarde.

    /// Chemin du fichier : C:\Users\<toi>\AppData\LocalLow\<Company>\<Product>\calibration_projecteur.txt
    public static string CalibrationFilePath =>
        System.IO.Path.Combine(Application.persistentDataPath, "calibration_projecteur.txt");

    /// Toutes les clés sauvegardées par Save().
    static System.Collections.Generic.List<string> AllKeys()
    {
        var keys = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 4; i++) { keys.Add(PrefKey + i + "x"); keys.Add(PrefKey + i + "y"); }
        foreach (var k in new[] { "camPos", "camRot", "inspPos", "inspRot" })
            foreach (var axis in new[] { "_x", "_y", "_z" })
                keys.Add(PrefKey + k + axis);
        keys.Add(PrefKey + "camFov");
        keys.Add(PrefKey + "inspFov");
        return keys;
    }

    /// Écrit toutes les valeurs (déjà mises dans les PlayerPrefs par Save) dans le fichier.
    static void ExportToFile()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var key in AllKeys())
                if (PlayerPrefs.HasKey(key))
                    sb.AppendLine(key + "=" + PlayerPrefs.GetFloat(key).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            System.IO.File.WriteAllText(CalibrationFilePath, sb.ToString());
            Debug.Log("Calibration écrite dans : " + CalibrationFilePath);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Impossible d'écrire le fichier de calibration : " + e.Message);
        }
    }

    /// Relit le fichier (s'il existe) et recopie ses valeurs dans les PlayerPrefs.
    static void ImportFromFile()
    {
        if (!System.IO.File.Exists(CalibrationFilePath)) return; // pas de fichier : on garde les PlayerPrefs
        try
        {
            foreach (var line in System.IO.File.ReadAllLines(CalibrationFilePath))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (float.TryParse(line.Substring(eq + 1), System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out float v))
                    PlayerPrefs.SetFloat(line.Substring(0, eq).Trim(), v);
            }
            Debug.Log("Calibration chargée depuis : " + CalibrationFilePath);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Impossible de lire le fichier de calibration : " + e.Message);
        }
    }

    /// Vrai pendant le mode calibration (touche C) : le jeu se met en pause.
    public bool IsCalibrating => calibrating;

    /// Quitte le mode manuel sans rien modifier (quand la webcam prend la main).
    public void ExitManual()
    {
        calibrating = false;
    }

    /// Appelé par WebcamAutoCalibrator : impose les 4 positions calculées par la webcam.
    /// Retourne false (et ne change rien) si les 4 positions sont incohérentes.
    public bool SetTargets(Vector2[] newTargets)
    {
        if (!IsGoodQuad(newTargets, 0.02f))
        {
            Debug.LogWarning("Calibration refusée : les 4 coins reçus sont incohérents. Rien n'a été modifié.");
            return false;
        }
        for (int i = 0; i < 4; i++) targets[i] = newTargets[i];
        calibrating = false;
        if (autoEstimateAfterWebcam) EstimateProjectorPosition();
        Save();
        return true;
    }

    // =====================================================================================
    // ESTIMATION AUTOMATIQUE DE LA POSITION DU PROJECTEUR
    // (pas besoin de comprendre les maths pour s'en servir : touche E, ou automatique après A)
    //
    // Idée : le socle est un rectangle connu. Selon l'endroit d'où le projecteur l'éclaire,
    // ce rectangle apparaît plus ou moins déformé (en trapèze) dans l'image du projecteur.
    // À partir de cette déformation on retrouve le zoom du projecteur, le décalage vertical
    // de son objectif, puis sa position 3D. Hypothèse : l'objectif est centré horizontalement
    // (vrai pour les projecteurs de salon) et la correction trapézoïdale (keystone) du
    // projecteur est DÉSACTIVÉE dans son menu.
    // =====================================================================================

    string lastEstimate = "";

    /// Calcule projectorPosition (et oriente la caméra vers la maquette). Retourne false si impossible.
    public bool EstimateProjectorPosition()
    {
        if (!CornersOk()) return false;

        // 1. Homographie : coins de la maquette (X, Z en unités Unity) -> image du projecteur.
        //    Coordonnées image exprimées en "largeurs d'image" : u centré au milieu, v depuis le bas.
        float aspect = (float)Screen.height / Screen.width;
        float groundY = 0f;
        var src = new Vector2[4];
        var dst = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            Vector3 p = worldCorners[i].position;
            groundY += p.y / 4f;
            src[i] = new Vector2(p.x, p.z);
            dst[i] = new Vector2(targets[i].x - 0.5f, targets[i].y * aspect);
        }
        double[] h = SolveHomography(src, dst);
        if (h == null) { Debug.LogWarning("Estimation impossible : coins mal placés (alignés ?)."); return false; }

        double[] g1 = { h[0], h[3], h[6] }; // colonne "X" de l'homographie
        double[] g2 = { h[1], h[4], h[7] }; // colonne "Z"
        double[] g3 = { h[2], h[5], 1.0 };  // colonne "origine"

        // 2. Recherche du zoom f (= ratio de projection) et de la hauteur cy de l'axe optique
        //    qui rendent le socle "rectangulaire" vu depuis le projecteur.
        //    On teste une grille de valeurs, puis on affine autour de la meilleure.
        //    Deux cas d'axe optique testés : près du bord bas ou du bord haut de l'image
        //    (projecteur posé ou retourné au plafond).
        double bestE = double.MaxValue, bestF = throwRatioHint, bestCy = 0, bestC0 = 0;
        foreach (double c0 in new[] { -0.1, 1.1 })
        {
            for (int i = 0; i <= 120; i++)
            {
                double f = throwRatioHint * System.Math.Exp(-1 + 2.0 * i / 120);
                for (int j = 0; j <= 120; j++)
                {
                    double cy = (-0.8 + 2.6 * j / 120) * aspect;
                    double e = EstimateCost(g1, g2, f, cy, aspect, c0);
                    if (e < bestE) { bestE = e; bestF = f; bestCy = cy; bestC0 = c0; }
                }
            }
        }
        double stepF = bestF * 0.02, stepC = 0.02 * aspect;
        for (int it = 0; it < 200 && stepF > 1e-7; it++)
        {
            bool improved = false;
            for (int k = 0; k < 4; k++)
            {
                double f2 = bestF + (k == 0 ? stepF : k == 1 ? -stepF : 0);
                double c2 = bestCy + (k == 2 ? stepC : k == 3 ? -stepC : 0);
                if (f2 <= 0.1) continue;
                double e = EstimateCost(g1, g2, f2, c2, aspect, bestC0);
                if (e < bestE) { bestE = e; bestF = f2; bestCy = c2; improved = true; }
            }
            if (!improved) { stepF *= 0.5; stepC *= 0.5; }
        }

        // 3. Position du projecteur : on "remonte" de l'image vers la maquette.
        double[] k1 = KVec(g1, bestF, bestCy), k2 = KVec(g2, bestF, bestCy), k3 = KVec(g3, bestF, bestCy);
        double n1 = Norm(k1), n2 = Norm(k2);
        double scale = 2.0 / (n1 + n2);
        double[] r1 = Mul(k1, 1 / n1), r2 = Mul(k2, 1 / n2);
        double[] r3 = Cross(r1, r2); r3 = Mul(r3, 1 / Norm(r3));
        double[] t = Mul(k3, scale);
        float camX = (float)-Dot(r1, t);
        float camZ = (float)-Dot(r2, t);
        float height = (float)System.Math.Abs(Dot(r3, t));

        if (float.IsNaN(camX + camZ + height) || height < 0.05f)
        {
            Debug.LogWarning("Estimation de la position du projecteur incohérente : position inchangée.");
            return false;
        }

        // 4. On applique : position calculée, caméra tournée vers le centre de la maquette.
        //    (La rotation et le FOV exacts n'ont pas d'importance : l'homographie s'en charge.)
        Vector3 center = Vector3.zero;
        foreach (var c in worldCorners) center += c.position / 4f;
        projectorPosition = new Vector3(camX, groundY + height, camZ);
        Vector3 upHint = Vector3.ProjectOnPlane(transform.up, Vector3.up);
        if (upHint.sqrMagnitude < 1e-4f) upHint = Vector3.left;
        projectorRotation = Quaternion.LookRotation(center - projectorPosition, upHint).eulerAngles;
        float halfH = Mathf.Max(Mathf.Abs(aspect - (float)bestCy), Mathf.Abs((float)bestCy), aspect * 0.5f);
        projectorFieldOfView = Mathf.Clamp(2f * Mathf.Atan(halfH / (float)bestF) * Mathf.Rad2Deg * 1.2f, 10f, 120f);
        ApplyCameraPose();

        lastEstimate = $"Position estimée {projectorPosition:F2} — ratio de projection {bestF:F2}, " +
                       $"axe optique à {bestCy / aspect * 100:F0}% de la hauteur d'image";
        Debug.Log(lastEstimate);
        return true;
    }

    /// Erreur à minimiser : 0 quand le socle redevient un vrai rectangle (angles droits, côtés
    /// à la bonne échelle). Plus un petit "rappel" vers des valeurs plausibles de projecteur,
    /// qui ne compte que quand les données ne suffisent pas à trancher.
    double EstimateCost(double[] g1, double[] g2, double f, double cy, double aspect, double c0)
    {
        double[] k1 = KVec(g1, f, cy), k2 = KVec(g2, f, cy);
        double n1 = Norm(k1), n2 = Norm(k2);
        double cos = Dot(k1, k2) / (n1 * n2);
        double rel = (n1 - n2) / (n1 + n2);
        double pf = System.Math.Log(f / throwRatioHint) / 0.2;
        double pc = (cy / aspect - c0) / 0.3;
        return cos * cos + rel * rel + 1e-5 * (pf * pf + pc * pc);
    }

    static double[] KVec(double[] g, double f, double cy) => new[] { g[0] / f, (g[1] - cy * g[2]) / f, g[2] };
    static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    static double Norm(double[] a) => System.Math.Sqrt(Dot(a, a));
    static double[] Mul(double[] a, double s) => new[] { a[0] * s, a[1] * s, a[2] * s };
    static double[] Cross(double[] a, double[] b) =>
        new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

    void OnGUI()
    {
        if (!calibrating) return;
        if (labelStyle == null)
        {
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            labelStyle.normal.textColor = Color.white;
        }

        for (int i = 0; i < 4; i++)
        {
            float x = targets[i].x * Screen.width;
            float y = (1f - targets[i].y) * Screen.height;
            bool active = !projectorMode && i == selected;
            int s = active ? crossSize * 2 : crossSize;
            int w = active ? 5 : 3;

            GUI.color = cornerColors[i];
            GUI.DrawTexture(new Rect(x - s / 2f, y - w / 2f, s, w), pixel);
            GUI.DrawTexture(new Rect(x - w / 2f, y - s / 2f, w, s), pixel);
            if (active)
            {
                float b = s * 0.35f;
                GUI.DrawTexture(new Rect(x - b, y - b, 2 * b, 3), pixel);
                GUI.DrawTexture(new Rect(x - b, y + b - 3, 2 * b, 3), pixel);
                GUI.DrawTexture(new Rect(x - b, y - b, 3, 2 * b), pixel);
                GUI.DrawTexture(new Rect(x + b - 3, y - b, 3, 2 * b), pixel);
            }
        }

        GUI.color = Color.white;
        if (projectorMode)
        {
            GUI.Label(new Rect(20, 20, 1400, 30),
                "CALIBRATION — PROJECTEUR (cale les toits)  |  Flèches : déplacer   PageHaut/Bas : hauteur   R : valeurs Inspector   E : position auto   P : mode coins   Entrée : valider",
                labelStyle);
            GUI.Label(new Rect(20, 50, 1400, 30),
                $"Position {projectorPosition:F3}   Rotation {projectorRotation:F1}   FOV {projectorFieldOfView:F1}",
                labelStyle);
            if (lastEstimate != "") GUI.Label(new Rect(20, 80, 1400, 30), lastEstimate, labelStyle);
        }
        else
        {
            GUI.Label(new Rect(20, 20, 1400, 30),
                $"CALIBRATION — COINS (cale le sol) — coin actif : {names[selected]}   |  1-4/Tab : choisir   Flèches/clic : déplacer   R : reset   E : position auto   P : mode projecteur   Entrée : valider",
                labelStyle);
        }
    }
}
