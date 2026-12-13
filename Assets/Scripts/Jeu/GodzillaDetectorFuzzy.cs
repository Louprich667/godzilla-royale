using System.Collections.Generic;
using UnityEngine;

/// DÉTECTION DE GODZILLA PAR LOGIQUE FLOUE (suite de GodzillaDetector).
///
/// Pourquoi : l'ancienne méthode répondait « oui / non » avec des seuils stricts (teinte ± 0,06,
/// saturation > 0,35...). Il suffisait qu'UN critère passe juste sous son seuil (lumière qui
/// change, rouge projeté sur la pièce) pour perdre la pièce d'un coup.
///
/// Principe (inférence floue de type Mamdani, sorties en singletons) :
///  1. FUZZIFICATION : pour chaque pixel, des DEGRÉS d'appartenance entre 0 et 1
///       T  = « teinte proche de celle de la pièce »   (fonction triangulaire / trapèze)
///       TL = « teinte assez proche »                  (même chose, plus large)
///       S  = « couleur saturée »                      (rampe)
///       V  = « assez lumineux »                       (rampe)
///       D  = « différent de la photo du fond »        (rampe)
///  2. RÈGLES (ET = minimum, OU = maximum) :
///       R1 : SI T  ET S ET V ET D      ALORS Godzilla = 1,0  (cas idéal)
///       R2 : SI TL ET S ET V ET D      ALORS Godzilla = 0,6  (teinte déformée par la projection)
///       R3 : SI T  ET V ET D           ALORS Godzilla = 0,5  (pièce délavée par le projecteur)
///       R4 : SI T  ET S ET NON D       ALORS Godzilla = 0,2  (bleu immobile : sans doute le décor)
///     Degré du pixel = maximum des règles (chaque règle pondérée par sa sortie).
///     Zone qui était déjà de la couleur de la pièce sur le fond : degré × 0,3.
///  3. TACHES : pixels dont le degré dépasse pixelThreshold, regroupés par voisinage.
///     Chaque tache est notée par une 2e étape floue :
///       « taille normale » (trapèze autour de la taille apprise), « intensité » (degré moyen),
///       « proche de la dernière position » (Godzilla ne se téléporte pas).
///     CONFIANCE = min(taille, intensité) × (0,5 + 0,5 × proximité). On garde la meilleure tache.
///     Hystérésis : il faut confidenceThreshold pour TROUVER la pièce, mais seulement
///     keepThreshold pour CONTINUER à la suivre.
///  4. APPRENTISSAGE EN LIGNE : quand la pièce est vue avec une forte confiance, la teinte de
///     référence et la taille attendue s'ajustent doucement à ce que voit la webcam (lumière du
///     moment), sans pouvoir dériver à plus de maxHueDrift de la teinte de départ.
public partial class GodzillaDetector
{
    [Header("Logique floue")]
    [Tooltip("Utiliser la détection par logique floue (sinon : ancienne méthode à seuils stricts)")]
    public bool useFuzzy = true;
    [Tooltip("Écart de teinte jusqu'auquel « teinte proche » vaut 1")]
    public float hueCore = 0.04f; // mesuré : Godzilla mauve ≈ 0,71 ; rues et décombres ≈ 0,55 ; disque blanc ≈ 0,50
    [Tooltip("Écart de teinte où « teinte proche » tombe à 0")]
    public float hueEdge = 0.10f;
    [Tooltip("Saturation : degré 0 en dessous, 1 au-dessus (rampe)")]
    public float satLow = 0.12f, satHigh = 0.40f;
    [Tooltip("Luminosité : degré 0 en dessous, 1 au-dessus (rampe)")]
    public float valLow = 0.06f, valHigh = 0.20f;
    [Tooltip("Trop clair : la pièce (mate, foncée) n'est jamais aussi lumineuse ; le disque blanc projeté et les reflets si")]
    public float brightLow = 0.70f, brightHigh = 0.90f;
    [Tooltip("Différence avec le fond (R+G+B) : degré 0 en dessous, 1 au-dessus (rampe)")]
    public float diffLow = 25f, diffHigh = 110f;
    [Tooltip("Degré minimal pour qu'un pixel fasse partie d'une tache")]
    [Range(0.05f, 0.9f)] public float pixelThreshold = 0.35f;
    [Tooltip("Confiance minimale pour TROUVER la pièce")]
    [Range(0.05f, 0.95f)] public float confidenceThreshold = 0.45f;
    [Tooltip("Confiance minimale pour CONTINUER à suivre la pièce déjà trouvée")]
    [Range(0.05f, 0.95f)] public float keepThreshold = 0.30f;
    [Tooltip("Taille attendue de la tache (cases d'analyse) — ajustée automatiquement")]
    public float expectedSize = 80f;
    [Tooltip("Apprentissage en ligne de la teinte et de la taille de la pièce")]
    public bool onlineLearning = true;
    [Range(0f, 0.3f)] public float learnRate = 0.05f;
    [Tooltip("Écart maximal entre la teinte apprise et la teinte de départ")]
    public float maxHueDrift = 0.04f; // l'apprentissage glissait vers le bleu des rues

    /// Confiance de la dernière détection (0..1).
    public float Confidence { get; private set; }

    float baseHue = -1f;     // teinte de départ (référence de l'apprentissage)
    float[] degree;          // degré « Godzilla » de chaque case d'analyse

    // --- Fonctions d'appartenance ---
    static float Ramp(float x, float a, float b) => b <= a ? (x >= b ? 1f : 0f) : Mathf.Clamp01((x - a) / (b - a));
    /// 1 tant que x ≤ core, puis descend jusqu'à 0 en x = edge.
    static float Shoulder(float x, float core, float edge) => 1f - Ramp(x, core, edge);
    static float Trapeze(float x, float a, float b, float c, float d) => Mathf.Min(Ramp(x, a, b), 1f - Ramp(x, c, d));

    static float HueDistance(float h1, float h2)
    {
        float d = Mathf.Abs(h1 - h2);
        return Mathf.Min(d, 1f - d); // la teinte fait le tour : 0,98 est proche de 0,02
    }

    /// Degré d'appartenance d'un pixel à « Godzilla » (règles R1..R4).
    float PixelDegree(Color32 c, bool hasBg, Color32 bg, bool ignored)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        float dh = HueDistance(h, targetHue);
        float T = Shoulder(dh, hueCore, hueEdge);
        float TL = Shoulder(dh, hueCore * 2f, hueEdge * 1.8f);
        if (TL <= 0f) return 0f; // couleur trop éloignée : inutile d'aller plus loin
        float S = Ramp(s, satLow, satHigh);
        float V = Ramp(v, valLow, valHigh);
        float D = hasBg ? Ramp(Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b), diffLow, diffHigh) : 0.7f;

        float r1 = Mathf.Min(Mathf.Min(T, S), Mathf.Min(V, D)) * 1.0f;
        float r2 = Mathf.Min(Mathf.Min(TL, S), Mathf.Min(V, D)) * 0.6f;
        float r3 = Mathf.Min(T, Mathf.Min(V, D)) * 0.5f;
        float r4 = Mathf.Min(Mathf.Min(T, S), 1f - D) * 0.2f;
        float g = Mathf.Max(Mathf.Max(r1, r2), Mathf.Max(r3, r4));
        g *= 1f - Ramp(v, brightLow, brightHigh); // R5 : « trop clair » => pas Godzilla
        return ignored ? g * 0.3f : g;
    }

    void AnalyseFuzzy(int w, int s, int gw, int gh)
    {
        if (baseHue < 0f) baseHue = targetHue;
        int n = gw * gh;
        if (degree == null || degree.Length != n) degree = new float[n];
        bool hasBg = background != null && background.Length == pixels.Length;
        var mask = new bool[n];
        statColor = statIgnored = statUnchanged = statKept = 0;

        // 1-2. Degré de chaque pixel
        for (int gy = 0; gy < gh; gy++)
            for (int gx = 0; gx < gw; gx++)
            {
                int gi = gy * gw + gx;
                float g = 0f;
                if (insideSocle == null || insideSocle[gi])
                {
                    int pi = (gy * s) * w + gx * s;
                    bool ignored = ignore != null && ignore[gi];
                    g = PixelDegree(pixels[pi], hasBg, hasBg ? background[pi] : default, ignored);
                    if (g > 0.05f) { statColor++; if (ignored) statIgnored++; }
                }
                degree[gi] = g;
                mask[gi] = g >= pixelThreshold;
                if (mask[gi]) statKept++;
                byte a = (byte)(Mathf.Clamp01(g) * 230f);
                maskPixels[gi] = g > 0.05f ? new Color32(255, 0, 255, a)
                               : (ignore != null && ignore[gi]) ? new Color32(0, 0, 0, 120)
                               : new Color32(0, 0, 0, 0);
            }
        statUnchanged = statColor - statKept;

        // 3. Taches + note floue de chacune
        var seen = new bool[n];
        var stack = new Stack<int>();
        var blob = new List<int>();
        float bestConf = 0f, bestScore = 0f; int bestSize = 0; Vector2 bestPoint = Vector2.zero; Vector3 bestMap = Vector3.zero;
        List<int> bestBlob = null;
        bool recent = hasStable && Time.time - lastSeenTime < 1.5f;
        int minSize = Mathf.Max(3, minBlobPixels / 3);
        for (int start = 0; start < n; start++)
        {
            if (!mask[start] || seen[start]) continue;
            blob.Clear();
            stack.Push(start); seen[start] = true;
            float sum = 0f;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                blob.Add(i);
                sum += degree[i];
                int x = i % gw, y = i / gw;
                // Voisins jusqu'à 2 cases : recolle les morceaux de la pièce coupés par un trait
                // projeté dessus (chemin de l'IA...) en une seule tache.
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if ((dx != 0 || dy != 0) && xx >= 0 && yy >= 0 && xx < gw && yy < gh) Visit(yy * gw + xx);
                    }
            }
            if (blob.Count < minSize) continue;

            float mSize = Trapeze(blob.Count, expectedSize * 0.15f, expectedSize * 0.4f, expectedSize * 4f, expectedSize * 10f);
            float mStrength = Ramp(sum / blob.Count, pixelThreshold, 0.75f); // pièce foncée : degré moyen mesuré ~0,6
            Vector2 pt = BlobPoint(blob, gw, gh);
            Vector3 map = Vector3.zero;
            float mNear = 0.6f; // pas de position récente : neutre
            if (imageToMap != null)
            {
                Vector2 m = ProjectionCalibrator.ApplyHomography(imageToMap, new Vector2((pt.x + 0.5f) / gw, (pt.y + 0.5f) / gh));
                map = new Vector3(m.x, 0f, m.y);
                if (recent) mNear = 1f - Ramp(GameVisuals.FlatDistance(map, stableMap), 0.08f, 0.5f);
            }
            // La proximité de l'ancienne position sert seulement à CHOISIR entre plusieurs taches ;
            // elle ne baisse plus la confiance (sinon la pièce déplacée loin n'était jamais reprise).
            float conf = Mathf.Min(mSize, mStrength);
            float score = conf * (0.5f + 0.5f * mNear);
            if (score > bestScore)
            {
                bestScore = score; bestConf = conf; bestSize = blob.Count; bestPoint = pt; bestMap = map;
                bestBlob = new List<int>(blob);
            }
        }
        void Visit(int j) { if (mask[j] && !seen[j]) { seen[j] = true; stack.Push(j); } }

        maskTex.SetPixels32(maskPixels);
        maskTex.Apply(false);
        lastMask = mask; lastGw = gw; lastStep = s;

        // 4. Décision avec hystérésis
        bool wasFound = found;
        Confidence = bestConf;
        foundSize = bestSize;
        found = bestBlob != null && bestConf >= (wasFound ? keepThreshold : confidenceThreshold);
        if (found)
        {
            foundUV = new Vector2((bestPoint.x + 0.5f) / gw, (bestPoint.y + 0.5f) / gh);
            if (imageToMap != null) foundMap = bestMap;
            if (onlineLearning && bestConf > 0.7f) Learn(bestBlob, w, s, gw);
        }
    }

    /// Apprentissage en ligne : la teinte de référence et la taille attendue suivent doucement
    /// ce que voit la webcam quand la détection est sûre.
    void Learn(List<int> blob, int w, int s, int gw)
    {
        float sx = 0f, sy = 0f; int k = 0;
        foreach (int gi in blob)
        {
            if (degree[gi] < 0.6f) continue;
            int pi = (gi / gw * s) * w + (gi % gw) * s;
            Color.RGBToHSV(pixels[pi], out float h, out _, out _);
            sx += Mathf.Cos(h * 2f * Mathf.PI); sy += Mathf.Sin(h * 2f * Mathf.PI); // moyenne d'un angle
            k++;
        }
        if (k < 5) return;
        float mean = Mathf.Atan2(sy, sx) / (2f * Mathf.PI);
        if (mean < 0f) mean += 1f;
        float dh = Mathf.DeltaAngle(targetHue * 360f, mean * 360f) / 360f;
        float nh = targetHue + dh * learnRate;
        float drift = Mathf.DeltaAngle(baseHue * 360f, nh * 360f) / 360f;
        drift = Mathf.Clamp(drift, -maxHueDrift, maxHueDrift);
        targetHue = Mathf.Repeat(baseHue + drift, 1f);
        expectedSize = Mathf.Lerp(expectedSize, blob.Count, learnRate);
    }
}
