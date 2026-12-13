using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// MUSIQUE ET BRUITAGES (ajouté automatiquement par GodzillaGame).
///
/// Sons dans Assets/Resources/Sons/ (générés par Outils/generer_sons.py, style rétro 8-bit) :
///   musique (boucle), jingle_victoire, jingle_defaite, rugissement.
///  - La musique tourne pendant la partie, à volume bas.
///  - Elle BAISSE automatiquement quand la voix parle (les annonces restent compréhensibles).
///  - Dans les dernières secondes du chrono elle ACCÉLÈRE peu à peu (tension).
public class GameMusic : MonoBehaviour
{
    public bool musicOn = true;
    [Range(0f, 1f)] public float musicVolume = 0.35f;
    [Range(0f, 1f)] public float sfxVolume = 1f;
    [Tooltip("Volume de la musique pendant que la voix parle (fraction du volume normal)")]
    [Range(0f, 1f)] public float duckFactor = 0.35f;
    [Tooltip("La musique accélère pendant les X dernières secondes du chrono")]
    public float tensionSeconds = 30f;
    [Tooltip("Vitesse de la musique à la toute fin du chrono (1 = normale)")]
    public float tensionPitch = 1.2f;

    AudioSource music, sfx;
    readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
    GameVoice voice;
    float duck = 1f, fade = 1f, targetPitch = 1f;
    bool fadingOut;

    public void Init(GameVoice v) => voice = v;

    void Awake()
    {
        music = gameObject.AddComponent<AudioSource>();
        music.loop = true;
        music.playOnAwake = false;
        music.spatialBlend = 0f;
        sfx = gameObject.AddComponent<AudioSource>();
        sfx.playOnAwake = false;
        sfx.spatialBlend = 0f;
        foreach (var c in Resources.LoadAll<AudioClip>("Sons")) clips[c.name] = c;
        if (clips.TryGetValue("musique", out var m)) music.clip = m;
        else Debug.LogWarning("Musique introuvable dans Assets/Resources/Sons (lancer Outils/generer_sons.py).");
    }

    public void StartMusic()
    {
        fadingOut = false;
        fade = 1f;
        targetPitch = 1f;
        music.pitch = 1f;
        if (musicOn && music.clip != null && !music.isPlaying) music.Play();
    }

    /// Arrête la musique en fondu (0 = tout de suite) et les bruitages programmés.
    public void StopMusic(bool immediate = false)
    {
        if (immediate) { music.Stop(); StopAllCoroutines(); sfx.Stop(); }
        else fadingOut = true;
    }

    /// secondsLeft = temps restant au chrono (très grand si pas de chrono).
    public void SetTension(float secondsLeft)
    {
        targetPitch = secondsLeft < tensionSeconds ? Mathf.Lerp(tensionPitch, 1f, secondsLeft / tensionSeconds) : 1f;
    }

    public void PlaySfx(string name, float delay = 0f)
    {
        if (!clips.TryGetValue(name, out var c)) return;
        if (delay <= 0f) sfx.PlayOneShot(c, sfxVolume);
        else StartCoroutine(Later(c, delay));
    }

    IEnumerator Later(AudioClip c, float delay)
    {
        yield return new WaitForSeconds(delay);
        sfx.PlayOneShot(c, sfxVolume);
    }

    void Update()
    {
        if (!musicOn && music.isPlaying) music.Stop();
        bool speaking = voice != null && voice.IsSpeaking;
        duck = Mathf.MoveTowards(duck, speaking ? duckFactor : 1f, Time.unscaledDeltaTime * 3f);
        if (fadingOut)
        {
            fade = Mathf.MoveTowards(fade, 0f, Time.unscaledDeltaTime * 2f);
            if (fade <= 0f) { music.Stop(); fadingOut = false; }
        }
        music.volume = musicVolume * duck * fade;
        music.pitch = Mathf.MoveTowards(music.pitch, targetPitch, Time.unscaledDeltaTime * 0.2f);
    }
}
