using System;
using System.Collections.Generic;
using UnityEngine;

/// RÉGLAGES EN JEU (touche O, ajouté automatiquement par GodzillaGame).
///
/// Un petit tableau pour modifier les paramètres pendant le Play, sans passer par l'Inspector :
/// durée des tours, vitesse de l'IA, taille de Godzilla, réglages de la détection webcam...
///  - Souris : boutons − / + ou glissière.
///  - Clavier : ↑ ↓ pour choisir une ligne, ← → pour changer la valeur (Maj = plus vite).
///  - Les valeurs sont ENREGISTRÉES (PlayerPrefs) et rechargées au prochain lancement.
///  - « Valeurs par défaut » remet les valeurs du code / de l'Inspector.
/// Le jeu est en pause tant que le tableau est ouvert.
public class GameSettingsPanel : MonoBehaviour
{
    class Param
    {
        public string group, label, unit, help;
        public float min, max, step, def;
        public Func<float> get;
        public Action<float> set;
        public string[] names; // pour un choix (oui/non, liste) au lieu d'un nombre
    }

    readonly List<Param> list = new List<Param>();
    GodzillaGame game;
    GodzillaDetector det;
    int selected;
    GUIStyle title, label, value, help, button, box;

    const string Prefix = "GodzillaRoyale_reglage_";

    public bool IsOpen { get; private set; }

    public void Toggle() => IsOpen = !IsOpen;

    public void Init(GodzillaGame g, GodzillaDetector d)
    {
        game = g;
        det = d;
        Build();
        foreach (var p in list)
        {
            p.def = p.get(); // valeur du code / de l'Inspector
            if (PlayerPrefs.HasKey(Prefix + p.label)) p.set(Clamp(p, PlayerPrefs.GetFloat(Prefix + p.label)));
        }
        game.ApplySettings();
        if (det != null) det.SettingsChanged();
    }

    void Build()
    {
        Add("Jeu", "Durée du tour de l'IA", "s", 3, 30, 1, () => game.turnSeconds, v => game.turnSeconds = v,
            "Temps pendant lequel l'IA avance.");
        Add("Jeu", "Durée du tour du joueur", "s", 3, 30, 1, () => game.playerTurnSeconds, v => game.playerTurnSeconds = v,
            "Temps pour placer Godzilla.");
        Add("Jeu", "Vitesse de l'IA", "u/s", 0.02f, 0.2f, 0.01f, () => game.aiSpeed, v => game.aiSpeed = v,
            "Distance par tour = vitesse × durée du tour de l'IA. La carte fait ~3,9 u de long.");
        Add("Jeu", "Rayon de Godzilla", "u", 0.03f, 0.12f, 0.005f, () => game.godzillaRadius, v => game.godzillaRadius = v,
            "Taille de la zone bloquée (0,06 ≈ 1,5 cm). Les décombres déjà posés gardent leur taille.");
        Add("Jeu", "Chemin de l'IA", "", 0, 1, 1, () => game.showAIPath ? 1 : 0, v => game.showAIPath = v > 0.5f,
            "Tracé jaune du chemin de l'IA. Caché = plus difficile, il faut deviner sa route (touche H).", "Caché", "Affiché");
        Add("Jeu", "Vie de la ville", "", 0, 1, 1, () => game.cityLifeOn ? 1 : 0,
            v => { game.cityLifeOn = v > 0.5f; if (game.Life != null) game.Life.SetOn(game.cityLifeOn); },
            "Verdure, arbres, lapins, voitures et eau animée. Purement décoratif (Non = carte d'origine).", "Non", "Oui");
        Add("Jeu", "Décombres", "", 0, 1, 1, () => game.leaveRubble ? 1 : 0, v => game.leaveRubble = v > 0.5f,
            "Godzilla laisse un blocage là où il était.", "Non", "Oui");
        Add("Jeu", "Distance de départ min.", "u", 0.5f, 3f, 0.1f, () => game.minStartDistance, v => game.minStartDistance = v,
            "Distance minimale entre le départ de l'IA et l'ISIB (à partir de la prochaine partie).");

        Add("Chrono", "Chrono de partie", "", 0, 1, 1, () => game.useGameClock ? 1 : 0, v => game.useGameClock = v > 0.5f,
            "Partie limitée dans le temps, chrono affiché dans le parc.", "Non", "Oui");
        Add("Chrono", "Durée de la partie", "min", 1, 10, 0.5f, () => game.gameClockMinutes, v => game.gameClockMinutes = v,
            "Appliqué à la prochaine partie (N) si une partie est en cours.");
        Add("Chrono", "Fin du chrono", "", 0, 1, 1, () => game.clockTimeoutPlayerWins ? 0 : 1, v => game.clockTimeoutPlayerWins = v < 0.5f,
            "Qui gagne si le temps est écoulé avant la fin de la partie ?", "Godzilla gagne", "L'IA gagne");
        Add("Chrono", "Taille du chrono", "u", 0.03f, 0.3f, 0.01f, () => game.clockTextSize, v => game.clockTextSize = v,
            "Hauteur des chiffres sur la maquette.");

        var voice = game.Voice;
        if (voice != null)
        {
            Add("Son", "Voix", "", 0, 1, 1, () => voice.voiceOn ? 1 : 0, v => voice.voiceOn = v > 0.5f,
                "Annonces vocales : compte à rebours, trop près de l'IA, victoire...", "Non", "Oui");
            var music = game.Music;
            if (music != null)
            {
                Add("Son", "Musique", "", 0, 1, 1, () => music.musicOn ? 1 : 0, v => music.musicOn = v > 0.5f,
                    "Musique rétro pendant la partie (elle baisse quand la voix parle).", "Non", "Oui");
                Add("Son", "Volume de la musique", "", 0, 1, 0.05f, () => music.musicVolume, v => music.musicVolume = v,
                    "Volume de la musique de fond.");
                Add("Son", "Volume des bruitages", "", 0, 1, 0.1f, () => music.sfxVolume, v => music.sfxVolume = v,
                    "Jingles de victoire / défaite et rugissement de Godzilla.");
            }
            Add("Son", "Volume des voix", "", 0, 1, 0.1f, () => voice.volume, v => voice.volume = v,
                "Volume des annonces (le son sort par la sortie audio du PC).");
        }

        if (det == null) return;
        Add("Détection", "Logique floue", "", 0, 1, 1, () => det.useFuzzy ? 1 : 0, v => det.useFuzzy = v > 0.5f,
            "Détection par logique floue (recommandé). Non = ancienne méthode à seuils stricts.", "Non", "Oui");
        Add("Détection", "Confiance minimale", "", 0.1f, 0.9f, 0.05f, () => det.confidenceThreshold, v => det.confidenceThreshold = v,
            "Logique floue : confiance nécessaire pour trouver la pièce (plus haut = moins de fausses détections).");
        Add("Détection", "Apprentissage en ligne", "", 0, 1, 1, () => det.onlineLearning ? 1 : 0, v => det.onlineLearning = v > 0.5f,
            "La couleur et la taille de la pièce s'ajustent à la lumière du moment.", "Non", "Oui");
        Add("Détection", "Teinte de la pièce", "", 0, 1, 0.01f, () => det.targetHue, v => det.targetHue = v,
            "0,6 = bleu, 0,33 = vert, 0 = rouge. Se règle tout seul avec T (vue V).");
        Add("Détection", "Tolérance de teinte", "", 0.01f, 0.25f, 0.01f, () => det.hueTolerance, v => det.hueTolerance = v,
            "Plus grand = accepte des couleurs plus éloignées (attention aux fausses détections).");
        Add("Détection", "Saturation minimale", "", 0, 1, 0.05f, () => det.minSaturation, v => det.minSaturation = v,
            "Plus grand = refuse les couleurs pâles (blanc, gris bleuté).");
        Add("Détection", "Luminosité minimale", "", 0, 1, 0.05f, () => det.minValue, v => det.minValue = v,
            "Plus grand = refuse les zones sombres.");
        Add("Détection", "Écart avec le fond", "", 0, 200, 5, () => det.backgroundDiff, v => det.backgroundDiff = Mathf.RoundToInt(v),
            "Différence minimale avec la photo du fond. Plus grand = moins de fausses détections, 0 = désactivé.");
        Add("Détection", "Taille minimale de la tache", "px", 3, 100, 1, () => det.minBlobPixels, v => det.minBlobPixels = Mathf.RoundToInt(v),
            "En dessous, on considère que ce n'est que du bruit.");
        Add("Détection", "Lissage", "", 0, 0.95f, 0.05f, () => det.smoothing, v => det.smoothing = v,
            "0 = suit tout de suite (tremble), 0,9 = très doux (en retard).");
        Add("Détection", "Zone morte", "u", 0, 0.05f, 0.002f, () => det.deadZone, v => det.deadZone = v,
            "Petits mouvements ignorés (bruit de la webcam).");
        Add("Détection", "Point de la tache", "", 0, 2, 1, () => (int)det.positionMode, v => det.positionMode = (GodzillaDetector.PositionMode)Mathf.RoundToInt(v),
            "Centre : webcam au-dessus. Pied en bas : webcam basse. Pied vers centre : objet haut.",
            "Centre", "Pied en bas", "Pied vers centre");
    }

    void Add(string group, string lbl, string unit, float min, float max, float step,
             Func<float> get, Action<float> set, string helpText, params string[] names)
    {
        list.Add(new Param
        {
            group = group, label = lbl, unit = unit, min = min, max = max, step = step,
            get = get, set = set, help = helpText, names = names.Length > 0 ? names : null
        });
    }

    static float Clamp(Param p, float v)
    {
        v = Mathf.Clamp(v, p.min, p.max);
        return p.min + Mathf.Round((v - p.min) / p.step) * p.step;
    }

    void Change(Param p, float v)
    {
        v = Clamp(p, v);
        if (Mathf.Approximately(v, p.get())) return;
        p.set(v);
        PlayerPrefs.SetFloat(Prefix + p.label, v);
        PlayerPrefs.Save();
        game.ApplySettings();
        if (det != null && p.group == "Détection") det.SettingsChanged();
    }

    void ResetAll()
    {
        foreach (var p in list)
        {
            p.set(p.def);
            PlayerPrefs.DeleteKey(Prefix + p.label);
        }
        PlayerPrefs.Save();
        game.ApplySettings();
        if (det != null) det.SettingsChanged();
    }

    string Show(Param p)
    {
        float v = p.get();
        if (p.names != null) return p.names[Mathf.Clamp(Mathf.RoundToInt(v), 0, p.names.Length - 1)];
        int dec = p.step >= 1f ? 0 : Mathf.Clamp(Mathf.CeilToInt(-Mathf.Log10(p.step) - 0.0001f), 0, 3);
        return v.ToString("F" + dec) + (p.unit.Length > 0 ? " " + p.unit : "");
    }

    void Update()
    {
        if (!IsOpen || list.Count == 0) return;
        if (Input.GetKeyDown(KeyCode.UpArrow)) selected = (selected + list.Count - 1) % list.Count;
        if (Input.GetKeyDown(KeyCode.DownArrow)) selected = (selected + 1) % list.Count;
        int dir = Input.GetKeyDown(KeyCode.RightArrow) ? 1 : Input.GetKeyDown(KeyCode.LeftArrow) ? -1 : 0;
        if (dir != 0)
        {
            var p = list[selected];
            bool fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            Change(p, p.get() + dir * p.step * (fast && p.names == null ? 5 : 1));
        }
    }

    void OnGUI()
    {
        if (!IsOpen) return;
        if (title == null)
        {
            box = new GUIStyle(GUI.skin.box);
            title = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            title.normal.textColor = Color.yellow;
            label = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleLeft };
            label.normal.textColor = Color.white;
            value = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            help = new GUIStyle(GUI.skin.label) { fontSize = 18, wordWrap = true, alignment = TextAnchor.UpperCenter };
            help.normal.textColor = new Color(0.8f, 0.9f, 1f);
            button = new GUIStyle(GUI.skin.button) { fontSize = 24, fontStyle = FontStyle.Bold };
        }

        const float rowH = 38f, W = 1000f;
        int groups = 0; string last = null;
        foreach (var p in list) if (p.group != last) { groups++; last = p.group; }
        float H = 70 + list.Count * rowH + groups * 40 + 130;
        var r = new Rect((Screen.width - W) / 2f, Mathf.Max(5f, (Screen.height - H) / 2f), W, H);
        GUI.color = new Color(1, 1, 1, 0.97f);
        GUI.Box(r, "", box); GUI.Box(r, "", box); GUI.Box(r, "", box); // plus opaque
        GUI.color = Color.white;

        float y = r.y + 10;
        GUI.Label(new Rect(r.x, y, W, 45), "RÉGLAGES  (O : fermer)", title);
        y += 55;
        last = null;
        for (int i = 0; i < list.Count; i++)
        {
            var p = list[i];
            if (p.group != last)
            {
                var g = new GUIStyle(label) { fontStyle = FontStyle.Bold };
                g.normal.textColor = Color.yellow;
                GUI.Label(new Rect(r.x + 20, y, W - 40, 36), "— " + p.group.ToUpper() + " —", g);
                y += 40; last = p.group;
            }
            if (i == selected)
            {
                GUI.color = new Color(1f, 1f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(r.x + 10, y, W - 20, rowH - 2), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            GUI.Label(new Rect(r.x + 25, y, 360, rowH), p.label, label);
            if (GUI.Button(new Rect(r.x + 390, y + 2, 44, rowH - 6), "−", button)) { selected = i; Change(p, p.get() - p.step); }
            GUI.Label(new Rect(r.x + 438, y, 190, rowH), Show(p), value);
            if (GUI.Button(new Rect(r.x + 632, y + 2, 44, rowH - 6), "+", button)) { selected = i; Change(p, p.get() + p.step); }
            float nv = GUI.HorizontalSlider(new Rect(r.x + 700, y + 14, W - 730, 20), p.get(), p.min, p.max);
            if (!Mathf.Approximately(nv, p.get())) { selected = i; Change(p, nv); }
            y += rowH;
        }

        y += 5;
        GUI.Label(new Rect(r.x + 30, y, W - 60, 50), list[selected].help, help);
        y += 60;
        if (GUI.Button(new Rect(r.x + W / 2 - 330, y, 320, 48), "Valeurs par défaut", button)) ResetAll();
        if (GUI.Button(new Rect(r.x + W / 2 + 10, y, 320, 48), "Fermer (O)", button)) IsOpen = false;
    }
}
