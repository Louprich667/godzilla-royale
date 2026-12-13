using System.Collections.Generic;
using UnityEngine;

/// VOIX DU JEU (ajouté automatiquement par GodzillaGame).
///
/// Les phrases sont des fichiers audio dans Assets/Resources/Voix/ (générés avec la synthèse
/// neurale Microsoft par Outils/generer_voix.py). Le nom du fichier sert d'identifiant :
/// Say("tour_joueur") joue Voix/tour_joueur.mp3.
///  - Variantes : tour_joueur__1, tour_joueur__2... Une est tirée au hasard, jamais deux fois
///    la même de suite, pour que les annonces ne soient pas répétitives.
///  - Une seule phrase à la fois ; les suivantes attendent dans une petite file.
///  - interrupt = true : coupe la phrase en cours (compte à rebours, victoire...).
///  - cooldown : ne pas répéter la même phrase trop souvent (« trop près de l'IA » pendant
///    que la pièce est posée au mauvais endroit, par exemple).
public class GameVoice : MonoBehaviour
{
    [Tooltip("Activer les annonces vocales")]
    public bool voiceOn = true;
    [Range(0f, 1f)] public float volume = 1f;

    AudioSource source;
    readonly Dictionary<string, List<AudioClip>> clips = new Dictionary<string, List<AudioClip>>();
    readonly Dictionary<string, int> lastVariant = new Dictionary<string, int>();
    readonly Queue<string> queue = new Queue<string>();
    readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>();

    void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f; // son « 2D » : même volume partout

        foreach (var c in Resources.LoadAll<AudioClip>("Voix"))
        {
            int sep = c.name.IndexOf("__", System.StringComparison.Ordinal);
            string id = sep >= 0 ? c.name.Substring(0, sep) : c.name;
            if (!clips.TryGetValue(id, out var list)) clips[id] = list = new List<AudioClip>();
            list.Add(c);
        }
        if (clips.Count == 0) Debug.LogWarning("Aucune voix trouvée dans Assets/Resources/Voix (lancer Outils/generer_voix.py).");

        // Il faut une « oreille » dans la scène pour entendre quelque chose
        if (FindObjectOfType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();
    }

    /// Durée d'une phrase en secondes (0 si absente).
    public float Length(string id) => clips.TryGetValue(id, out var c) ? c[0].length : 0f;

    public void Say(string id, bool interrupt = false, float cooldown = 0f)
    {
        if (!voiceOn || !clips.ContainsKey(id)) return;
        if (cooldown > 0f && lastPlayed.TryGetValue(id, out float t) && Time.unscaledTime - t < cooldown) return;
        lastPlayed[id] = Time.unscaledTime;

        if (interrupt)
        {
            queue.Clear();
            Play(id);
        }
        else if (!source.isPlaying && queue.Count == 0) Play(id);
        else if (queue.Count < 3 && !queue.Contains(id)) queue.Enqueue(id);
    }

    /// Vrai pendant qu'une phrase est en train d'être dite (la musique baisse).
    public bool IsSpeaking => source != null && source.isPlaying;

    /// Dit une phrase après un délai (ex. : après le jingle de fin).
    public void SayAfter(string id, float delay) => StartCoroutine(SayLater(id, delay));

    System.Collections.IEnumerator SayLater(string id, float delay)
    {
        yield return new WaitForSeconds(delay);
        Say(id, true);
    }

    public void Stop()
    {
        StopAllCoroutines();
        queue.Clear();
        if (source != null) source.Stop();
    }

    void Play(string id)
    {
        var list = clips[id];
        int i = Random.Range(0, list.Count);
        if (list.Count > 1 && lastVariant.TryGetValue(id, out int last) && i == last) i = (i + 1) % list.Count;
        lastVariant[id] = i;
        source.Stop();
        source.clip = list[i];
        source.volume = volume;
        source.Play();
    }

    void Update()
    {
        source.volume = volume;
        if (!voiceOn) { Stop(); return; }
        if (!source.isPlaying && queue.Count > 0) Play(queue.Dequeue());
    }
}
