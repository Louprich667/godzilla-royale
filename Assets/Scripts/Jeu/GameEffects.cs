using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// EFFETS DE FIN DE PARTIE (ajouté automatiquement par GodzillaGame). Tout est créé par code
/// avec le système de particules de Unity : aucun fichier à importer.
///  - Fire(...)     : l'IA a PERDU -> la ville prend feu. Les foyers s'allument près de l'IA
///                    encerclée puis se propagent sur toute la carte (flammes, braises, fumée)
///                    et une lueur orange vacille sur toute la maquette.
///  - Confetti(...) : l'IA a GAGNÉ -> explosion de confettis depuis l'ISIB + ondes dorées.
///  - Clear()       : efface tout (nouvelle partie).
public class GameEffects : MonoBehaviour
{
    [Header("Incendie (victoire du joueur)")]
    [Tooltip("Nombre de foyers d'incendie sur la carte")]
    public int fireCount = 45;
    [Tooltip("Durée de la propagation du feu sur toute la carte (secondes)")]
    public float fireSpreadSeconds = 5f;

    [Header("Confettis (victoire de l'IA)")]
    public int confettiBursts = 4;
    public int confettiPerBurst = 160;

    // Socle de la maquette (voir CLAUDE.md : coins trouvés dans le FBX)
    static readonly Vector2 MapMin = new Vector2(-1.05f, -0.028f), MapMax = new Vector2(1.542f, 3.853f);

    readonly List<GameObject> spawned = new List<GameObject>();
    Material fireMat, smokeMat, confettiMat;
    Texture2D softDot;
    Coroutine running;

    // -------------------------------------------------------------------------------------

    public void Clear()
    {
        StopAllCoroutines(); // aussi les ondes dorées (lancées à part) : sinon elles animent un anneau détruit
        running = null;
        foreach (var g in spawned) if (g != null) Destroy(g);
        spawned.Clear();
    }

    public void Fire(Vector3 origin, float groundY)
    {
        Clear();
        running = StartCoroutine(FireRoutine(origin, groundY));
    }

    public void Confetti(Vector3 isib, float groundY)
    {
        Clear();
        running = StartCoroutine(ConfettiRoutine(new Vector3(isib.x, groundY, isib.z)));
    }

    // -------------------------------------------------------------------------------------
    // Incendie
    // -------------------------------------------------------------------------------------

    IEnumerator FireRoutine(Vector3 origin, float groundY)
    {
        Materials();

        // Lueur orange sur toute la carte, qui monte puis vacille
        var glow = MakeQuad("Lueur incendie", groundY + 0.003f, new Color(1f, 0.35f, 0f, 0f), 3009);
        var glowMat = glow.GetComponent<MeshRenderer>().sharedMaterial;

        // Places des foyers : au hasard sur la carte, allumés du plus proche de l'IA au plus loin
        var spots = new List<Vector3>();
        for (int i = 0; i < fireCount; i++)
            spots.Add(new Vector3(Random.Range(MapMin.x + 0.1f, MapMax.x - 0.1f), groundY, Random.Range(MapMin.y + 0.1f, MapMax.y - 0.1f)));
        spots.Add(new Vector3(origin.x, groundY, origin.z));
        spots.Sort((a, b) => GameVisuals.FlatDistance(a, origin).CompareTo(GameVisuals.FlatDistance(b, origin)));
        float maxD = Mathf.Max(0.01f, GameVisuals.FlatDistance(spots[spots.Count - 1], origin));

        float t0 = Time.time;
        int next = 0;
        while (true)
        {
            float t = Time.time - t0;
            // Allume les foyers dont « l'heure » est venue (le feu avance comme une onde)
            while (next < spots.Count && GameVisuals.FlatDistance(spots[next], origin) / maxD * fireSpreadSeconds <= t)
            {
                MakeFire(spots[next], next == 0 ? 1.6f : Random.Range(0.8f, 1.3f));
                next++;
            }
            // Lueur : monte en 2 s puis vacille
            float a = Mathf.Clamp01(t / 2f) * (0.28f + 0.07f * Mathf.Sin(t * 9f) + 0.05f * Mathf.Sin(t * 23f));
            glowMat.color = new Color(1f, 0.32f + 0.08f * Mathf.Sin(t * 5f), 0f, a);
            yield return null;
        }
    }

    void MakeFire(Vector3 p, float scale)
    {
        // Flammes
        var flames = NewSystem("Flammes", p, fireMat, 3012);
        var m = flames.main;
        m.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.08f * scale, 0.25f * scale);
        m.startSize = new ParticleSystem.MinMaxCurve(0.07f * scale, 0.16f * scale);
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        m.maxParticles = 300;
        var em = flames.emission; em.rateOverTime = 45f * scale;
        var sh = flames.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.05f * scale;
        sh.rotation = new Vector3(-90f, 0f, 0f); // cercle à plat, particules vers le haut
        var col = flames.colorOverLifetime; col.enabled = true;
        col.color = Gradient(new[] { new Color(1f, 0.95f, 0.5f), new Color(1f, 0.55f, 0.05f), new Color(0.85f, 0.12f, 0f) },
                             new[] { 0.9f, 0.8f, 0f });
        var size = flames.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));
        var noise = flames.noise; noise.enabled = true; noise.strength = 0.08f; noise.frequency = 2f;
        flames.Play();

        // Braises (petites étincelles qui s'envolent)
        var embers = NewSystem("Braises", p, fireMat, 3013);
        m = embers.main;
        m.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.5f);
        m.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.018f);
        m.startColor = new Color(1f, 0.7f, 0.2f);
        em = embers.emission; em.rateOverTime = 12f * scale;
        sh = embers.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 35f; sh.radius = 0.04f;
        sh.rotation = new Vector3(-90f, 0f, 0f);
        noise = embers.noise; noise.enabled = true; noise.strength = 0.2f; noise.frequency = 1.5f;
        col = embers.colorOverLifetime; col.enabled = true;
        col.color = Gradient(new[] { new Color(1f, 0.85f, 0.3f), new Color(1f, 0.3f, 0f) }, new[] { 1f, 0f });
        embers.Play();

        // Fumée (sombre, lente, qui s'étale)
        var smoke = NewSystem("Fumée", p + Vector3.up * 0.05f, smokeMat, 3011);
        m = smoke.main;
        m.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
        m.startSize = new ParticleSystem.MinMaxCurve(0.12f * scale, 0.22f * scale);
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        em = smoke.emission; em.rateOverTime = 6f * scale;
        sh = smoke.shape; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.06f * scale;
        sh.rotation = new Vector3(-90f, 0f, 0f);
        col = smoke.colorOverLifetime; col.enabled = true;
        col.color = Gradient(new[] { new Color(0.15f, 0.12f, 0.1f), new Color(0.1f, 0.1f, 0.1f) }, new[] { 0.45f, 0f });
        size = smoke.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.7f, 1f, 1.8f));
        smoke.Play();
    }

    // -------------------------------------------------------------------------------------
    // Confettis
    // -------------------------------------------------------------------------------------

    IEnumerator ConfettiRoutine(Vector3 p)
    {
        Materials();

        var ps = NewSystem("Confettis", p, confettiMat, 3014);
        var m = ps.main;
        m.loop = false;
        m.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
        m.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        m.startSize = new ParticleSystem.MinMaxCurve(0.022f, 0.04f);
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        m.gravityModifier = 0.06f;
        m.maxParticles = confettiBursts * confettiPerBurst + 50;
        var startCol = new Gradient();
        startCol.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.2f, 0.3f), 0f), new GradientColorKey(new Color(1f, 0.85f, 0.1f), 0.25f),
                    new GradientColorKey(new Color(0.2f, 0.85f, 0.3f), 0.5f), new GradientColorKey(new Color(0.2f, 0.6f, 1f), 0.75f),
                    new GradientColorKey(new Color(0.85f, 0.3f, 1f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        m.startColor = new ParticleSystem.MinMaxGradient(startCol) { mode = ParticleSystemGradientMode.RandomColor };
        var em = ps.emission; em.rateOverTime = 0f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 55f; sh.radius = 0.03f;
        sh.rotation = new Vector3(-90f, 0f, 0f);
        var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
        var drag = ps.limitVelocityOverLifetime; drag.enabled = true; drag.drag = 1.2f;
        var noise = ps.noise; noise.enabled = true; noise.strength = 0.25f; noise.frequency = 1.2f;
        var col = ps.colorOverLifetime; col.enabled = true;
        col.color = Gradient(new[] { Color.white, Color.white }, new[] { 1f, 0f }, 0.8f);

        // Ondes dorées qui partent de l'ISIB
        for (int b = 0; b < confettiBursts; b++)
        {
            ps.Emit(confettiPerBurst);
            StartCoroutine(Shockwave(p));
            yield return new WaitForSeconds(0.6f);
        }
    }

    IEnumerator Shockwave(Vector3 p)
    {
        var ring = GameVisuals.MakeLine("Onde ISIB", transform, 0.012f, new Color(1f, 0.85f, 0.2f, 1f), 3010);
        spawned.Add(ring.gameObject);
        for (float t = 0f; t < 1.2f; t += Time.deltaTime)
        {
            if (ring == null) yield break; // effacé entre-temps (nouvelle partie)
            float k = t / 1.2f;
            ring.startColor = ring.endColor = new Color(1f, 0.85f, 0.2f, 1f - k);
            GameVisuals.SetCircle(ring, p + Vector3.up * 0.004f, 0.05f + k * 0.6f);
            yield return null;
        }
        if (ring != null) Destroy(ring.gameObject);
    }

    // -------------------------------------------------------------------------------------
    // Outils
    // -------------------------------------------------------------------------------------

    ParticleSystem NewSystem(string name, Vector3 p, Material mat, int queue)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = p;
        spawned.Add(go);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // pour pouvoir le régler
        var m = ps.main;
        m.duration = 5f;
        m.loop = true;
        m.playOnAwake = false;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startColor = Color.white;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        mat.renderQueue = queue;
        return ps;
    }

    GameObject MakeQuad(string name, float y, Color c, int queue)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var mesh = new Mesh
        {
            vertices = new[] { new Vector3(MapMin.x, y, MapMin.y), new Vector3(MapMax.x, y, MapMin.y),
                               new Vector3(MapMax.x, y, MapMax.y), new Vector3(MapMin.x, y, MapMax.y) },
            triangles = new[] { 0, 2, 1, 0, 3, 2 }
        };
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = GameVisuals.MakeMaterial(c, queue);
        spawned.Add(go);
        return go;
    }

    void Materials()
    {
        if (softDot == null)
        {
            // Petit disque flou (texture des flammes et de la fumée)
            const int N = 64;
            softDot = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N / 2f, N / 2f)) / (N / 2f);
                    byte a = (byte)(255 * Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d));
                    px[y * N + x] = new Color32(255, 255, 255, a);
                }
            softDot.SetPixels32(px);
            softDot.Apply();
        }
        // Flammes en mode « additif » (s'ajoutent à la lumière : très lumineuses sur la maquette)
        Shader add = Shader.Find("Legacy Shaders/Particles/Additive");
        Shader alpha = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        Shader sprite = Shader.Find("Sprites/Default");
        if (fireMat == null) fireMat = new Material(add != null ? add : sprite) { mainTexture = softDot };
        if (smokeMat == null) smokeMat = new Material(alpha != null ? alpha : sprite) { mainTexture = softDot };
        if (confettiMat == null) confettiMat = new Material(sprite); // sans texture : petits carrés
    }

    static Gradient Gradient(Color[] colors, float[] alphas, float fadeStart = 0f)
    {
        var g = new Gradient();
        var ck = new GradientColorKey[colors.Length];
        for (int i = 0; i < colors.Length; i++) ck[i] = new GradientColorKey(colors[i], colors.Length == 1 ? 0f : i / (float)(colors.Length - 1));
        GradientAlphaKey[] ak;
        if (fadeStart > 0f) ak = new[] { new GradientAlphaKey(alphas[0], 0f), new GradientAlphaKey(alphas[0], fadeStart), new GradientAlphaKey(alphas[alphas.Length - 1], 1f) };
        else
        {
            ak = new GradientAlphaKey[alphas.Length];
            for (int i = 0; i < alphas.Length; i++) ak[i] = new GradientAlphaKey(alphas[i], alphas.Length == 1 ? 0f : i / (float)(alphas.Length - 1));
        }
        g.SetKeys(ck, ak);
        return g;
    }
}
