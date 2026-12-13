using System;
using System.IO;
using UnityEngine;

/// ENREGISTREMENT DES PARTIES (ajouté automatiquement par GodzillaGame).
///
/// Chaque partie est écrite dans son propre dossier :
///   <persistentDataPath>/parties/AAAA-MM-JJ_HH-MM-SS/
///     journal.txt  : ce qui s'est passé, tour par tour (longueur du chemin de l'IA, détours
///                    provoqués par Godzilla, refus de placement, résultat...)
///     01_....png   : une capture de l'écran à chaque changement de tour et à la fin
///     01_..._webcam.png : ce que voyait la webcam au même moment (magenta = pixels de la pièce,
///                    sombre = zones ignorées, croix verte = position trouvée)
/// Ces fichiers servent à analyser les parties pour régler l'équilibrage du jeu.
public class GameRecorder : MonoBehaviour
{
    [Tooltip("Enregistrer chaque partie (journal + captures)")]
    public bool record = true;
    [Tooltip("Prendre une capture d'écran à chaque tour")]
    public bool screenshots = true;
    [Tooltip("Avec chaque capture, enregistrer aussi l'image de la WEBCAM (pixels détectés en magenta)")]
    public bool webcamImages = true;

    [HideInInspector] public GodzillaDetector detector;

    string folder;
    float t0;
    int shot;

    public bool Active => folder != null;

    public void Begin()
    {
        if (!record) return;
        folder = Path.Combine(Application.persistentDataPath, "parties", DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
        Directory.CreateDirectory(folder);
        t0 = Time.time;
        shot = 0;
    }

    public void Log(string line)
    {
        if (!Active) return;
        File.AppendAllText(Path.Combine(folder, "journal.txt"), $"[{Time.time - t0,6:F1} s] {line}{Environment.NewLine}");
    }

    public void Shot(string name)
    {
        if (!Active || !screenshots) return;
        shot++;
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"{shot:00}_{name}.png"));
        if (webcamImages && detector != null) detector.SaveDebugImage(Path.Combine(folder, $"{shot:00}_{name}_webcam.png"));
    }

    public void End(string result)
    {
        if (!Active) return;
        Log(result);
        Shot("fin");
        Debug.Log("Partie enregistrée dans : " + folder);
        folder = null;
    }
}
