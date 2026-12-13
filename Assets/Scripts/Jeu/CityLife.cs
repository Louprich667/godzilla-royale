using System.Collections.Generic;
using UnityEngine;

/// VIE DE LA VILLE (ajouté automatiquement par GodzillaGame) — purement décoratif.
/// Inspiré du vrai quartier (Parc de Bruxelles, Jardin botanique, toits bruxellois) :
///  - Espaces verts : pelouse texturée + allées en gravier (les allées = les chemins du modèle 3D),
///    arbres en bosquets et le long des allées, qui bougent un peu au vent. Même rendu pour les 2 parcs.
///  - Lapins qui sautillent sur les pelouses et détalent quand Godzilla approche.
///  - Voitures dans les rues (A* avec un filtre : JAMAIS dans les parcs), demi-tour devant Godzilla
///    et les décombres, panique quand la ville brûle.
///  - Toits : couleur différente par bâtiment (ardoise, zinc, tuiles, toits plats…) + texture ;
///    routes en asphalte texturé ; eau qui scintille.
/// Rien ne bloque le jeu, tout est dessiné SOUS l'IA, son chemin et Godzilla, jamais en bleu
/// (pour ne pas tromper la webcam). Désactivable dans le tableau O (« Vie de la ville »).
public class CityLife : MonoBehaviour
{
    public bool lifeOn = true;
    [Tooltip("Contour du Jardin botanique (coordonnées carte X, Z)")]
    public Vector2[] botanicalGarden =
    {
        new Vector2(-0.350f, -0.023f), new Vector2(-0.263f, 0.384f),
        new Vector2(0.036f, 0.327f), new Vector2(0.156f, -0.022f)
    };
    public int treesPark = 70;
    public int treesGarden = 22;
    public int rabbitCount = 8;
    public int carCount = 12;
    public float carSpeed = 0.12f;
    public bool textureRoofs = true;
    public Color grassDark = new Color(0.08f, 0.42f, 0.08f);
    public Color grassLight = new Color(0.30f, 0.72f, 0.14f);
    public Color gravel = new Color(0.86f, 0.80f, 0.64f);

    StreetGrid grid;
    GodzillaGame game;
    GameObject root;
    float groundY, cs, ox, oz;

    class Zone { public Vector2[] poly; public float y; }
    readonly List<Zone> zones = new List<Zone>();
    bool[] carOk;         // case de rue autorisée aux voitures (pas dans un parc)
    readonly List<int> carCells = new List<int>();

    class Tree { public Transform t; public Vector3 basePos; public float phase; }
    class Rabbit { public Transform t; public Vector3 from, to; public float hopT = 1f, wait; public bool fleeing; }
    class Car { public Transform t; public List<Vector3> path = new List<Vector3>(); public int next; public float speed, retry; }
    readonly List<Tree> trees = new List<Tree>();
    readonly List<Rabbit> rabbits = new List<Rabbit>();
    readonly List<Car> cars = new List<Car>();

    readonly List<Material> water = new List<Material>();
    readonly List<Color> waterBase = new List<Color>();
    readonly List<Color> waterOrig = new List<Color>();
    readonly List<Material> retextured = new List<Material>();
    readonly List<Shader> originalShaders = new List<Shader>();
    Shader worldShader;

    Material sharedMat;
    bool panic;
    Vector3 panicOrigin;

    // -------------------------------------------------------------------------------------

    public void Init(StreetGrid g, GodzillaGame gm)
    {
        grid = g; game = gm; groundY = g.GroundY; cs = g.cellSize;
        Vector3 c0 = g.CellCenter(0);
        ox = c0.x - cs * 0.5f; oz = c0.z - cs * 0.5f;
        root = new GameObject("Vie de la ville");
        root.transform.SetParent(transform, false);
        sharedMat = GameVisuals.MakeMaterial(Color.white, 2991);

        BuildZones();
        foreach (var z in zones) MakeLawn(z);
        BuildCarNetwork();
        SpawnTrees(0, treesPark);
        if (zones.Count > 1) SpawnTrees(1, treesGarden);
        for (int i = 0; i < rabbitCount; i++) SpawnRabbit();
        for (int i = 0; i < carCount; i++) SpawnCar();
        CollectWater();
        if (textureRoofs) TextureCity();
        SetOn(lifeOn);
    }

    public void SetOn(bool on)
    {
        lifeOn = on;
        if (root != null) root.SetActive(on);
        for (int i = 0; i < water.Count; i++) water[i].color = on ? waterBase[i] : waterOrig[i];
        for (int i = 0; i < retextured.Count; i++)
            if (retextured[i] != null) retextured[i].shader = on ? worldShader : originalShaders[i];
    }

    /// La ville brûle : tout le monde fuit loin de origin.
    public void Panic(Vector3 origin) { panic = true; panicOrigin = origin; foreach (var c in cars) Reroute(c); }
    public void Calm()
    {
        panic = false;
        // Après l'incendie les lapins sont hors du parc, où ils ne peuvent plus sauter
        // (sauts limités à la pelouse) : on les remet sur une pelouse au hasard.
        foreach (var r in rabbits)
        {
            if (r.t == null || IsLawn(r.t.position)) continue;
            int zone = Random.value < 0.6f ? 0 : 1;
            if (!RandomLawn(zone, out Vector3 p) && !RandomLawn(0, out p)) continue;
            r.t.position = p + Vector3.up * 0.004f;
            r.t.localScale = Vector3.one;
            r.from = r.to = r.t.position; r.hopT = 1f; r.fleeing = false;
            r.wait = Random.Range(0f, 2f);
        }
    }

    // -------------------------------------------------------------------------------------
    // Zones vertes : le parc (enveloppe du matériau « Parc ») et le Jardin botanique
    // -------------------------------------------------------------------------------------

    void BuildZones()
    {
        var parkPts = new List<Vector2>();
        var renderers = FindObjectsOfType<Renderer>();
        foreach (var r in renderers)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
            var mats = r.sharedMaterials;
            for (int k = 0; k < mats.Length && k < mf.sharedMesh.subMeshCount; k++)
            {
                if (mats[k] == null || !mats[k].name.StartsWith("Parc")) continue;
                var v = mf.sharedMesh.vertices;
                foreach (int t in mf.sharedMesh.GetTriangles(k))
                { Vector3 w = r.transform.TransformPoint(v[t]); parkPts.Add(new Vector2(w.x, w.z)); }
            }
        }
        if (parkPts.Count >= 3) zones.Add(new Zone { poly = ConvexHull(parkPts) });
        if (botanicalGarden.Length >= 3) zones.Add(new Zone { poly = botanicalGarden });

        // Hauteur du sol dans chaque zone (le Jardin botanique est en terrasses) : sommet le plus haut
        // « au niveau du sol » (on ignore les bâtiments), pour que la pelouse ne passe pas dessous.
        foreach (var z in zones) z.y = groundY;
        foreach (var r in renderers)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable || r.transform.IsChildOf(transform)) continue;
            foreach (var lv in mf.sharedMesh.vertices)
            {
                Vector3 w = r.transform.TransformPoint(lv);
                if (w.y > groundY + grid.buildingHeightThreshold || w.y < groundY - 0.01f) continue;
                foreach (var z in zones) if (w.y > z.y && InPoly(new Vector2(w.x, w.z), z.poly)) z.y = w.y;
            }
        }
    }

    static Vector2[] ConvexHull(List<Vector2> pts)
    {
        pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        var h = new List<Vector2>();
        for (int pass = 0; pass < 2; pass++)
        {
            int start = h.Count;
            for (int i = 0; i < pts.Count; i++)
            {
                var p = pts[pass == 0 ? i : pts.Count - 1 - i];
                while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], p) <= 0f) h.RemoveAt(h.Count - 1);
                h.Add(p);
            }
            h.RemoveAt(h.Count - 1);
        }
        return h.ToArray();
    }

    static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

    static bool InPoly(Vector2 p, Vector2[] poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                inside = !inside;
        return inside;
    }

    int CellAt(Vector2 q)
    {
        int x = Mathf.FloorToInt((q.x - ox) / cs), y = Mathf.FloorToInt((q.y - oz) / cs);
        return grid.InBounds(x, y) ? grid.Index(x, y) : -1;
    }

    bool IsAlley(Vector2 q) { int c = CellAt(q); return c >= 0 && grid.IsWalkable(c); }

    int ZoneOf(Vector3 p)
    {
        var q = new Vector2(p.x, p.z);
        for (int i = 0; i < zones.Count; i++) if (InPoly(q, zones[i].poly)) return i;
        return -1;
    }

    /// Pelouse : dans une zone verte et pas sur une allée.
    bool IsLawn(Vector3 p) => ZoneOf(p) >= 0 && !IsAlley(new Vector2(p.x, p.z));

    bool RandomLawn(int zone, out Vector3 p)
    {
        p = Vector3.zero;
        if (zone < 0 || zone >= zones.Count) return false;
        var poly = zones[zone].poly;
        Vector2 min = poly[0], max = poly[0];
        foreach (var v in poly) { min = Vector2.Min(min, v); max = Vector2.Max(max, v); }
        for (int tries = 0; tries < 60; tries++)
        {
            var q = new Vector2(Random.Range(min.x, max.x), Random.Range(min.y, max.y));
            if (!InPoly(q, poly) || IsAlley(q)) continue;
            p = new Vector3(q.x, zones[zone].y, q.y);
            return true;
        }
        return false;
    }

    /// Distance (en cases) jusqu'à l'allée la plus proche, limitée à 4.
    int AlleyDistance(Vector2 q)
    {
        for (int d = 1; d <= 4; d++)
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                if (IsAlley(q + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * cs * d)) return d;
            }
        return 5;
    }

    void MakeLawn(Zone z)
    {
        Vector2 min = z.poly[0], max = z.poly[0];
        foreach (var v in z.poly) { min = Vector2.Min(min, v); max = Vector2.Max(max, v); }
        float px = cs / 3f;
        int w = Mathf.Clamp(Mathf.CeilToInt((max.x - min.x) / px), 8, 512);
        int h = Mathf.Clamp(Mathf.CeilToInt((max.y - min.y) / px), 8, 512);
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var cols = new Color[w * h];
        float seed = Random.value * 100f;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var q = new Vector2(min.x + (x + 0.5f) * (max.x - min.x) / w, min.y + (y + 0.5f) * (max.y - min.y) / h);
                if (!InPoly(q, z.poly)) { cols[y * w + x] = Color.clear; continue; }
                float n1 = Mathf.PerlinNoise(q.x * 40f + seed, q.y * 40f), n2 = Mathf.PerlinNoise(q.x * 160f, q.y * 160f + seed);
                Color c = IsAlley(q)
                    ? gravel * (0.92f + 0.12f * n2)
                    : Color.Lerp(grassDark, grassLight, Mathf.Clamp01(0.25f + 0.6f * n1 + 0.3f * (n2 - 0.5f) + Random.Range(-0.08f, 0.08f)));
                c.a = 1f;
                cols[y * w + x] = c;
            }
        tex.SetPixels(cols); tex.Apply();

        var mesh = new Mesh();
        float yy = z.y + 0.0015f;
        mesh.vertices = new[] { new Vector3(min.x, yy, min.y), new Vector3(max.x, yy, min.y), new Vector3(max.x, yy, max.y), new Vector3(min.x, yy, max.y) };
        mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        var go = new GameObject("Pelouse");
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mat = GameVisuals.MakeMaterial(Color.white, 2990);
        mat.mainTexture = tex;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // -------------------------------------------------------------------------------------
    // Petits maillages colorés (matériau partagé → peu coûteux)
    // -------------------------------------------------------------------------------------

    static void Disc(List<Vector3> v, List<Color> c, List<int> t, Vector3 center, float rx, float rz, Color col, int seg = 14)
    {
        int b = v.Count;
        v.Add(center); c.Add(col);
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            v.Add(center + new Vector3(Mathf.Cos(a) * rx, 0f, Mathf.Sin(a) * rz)); c.Add(col);
            t.Add(b); t.Add(b + 1 + (i + 1) % seg); t.Add(b + 1 + i);
        }
    }

    static void Rect(List<Vector3> v, List<Color> c, List<int> t, float halfW, float halfL, float z, float y, Color col)
    {
        int b = v.Count;
        v.Add(new Vector3(-halfW, y, z - halfL)); v.Add(new Vector3(halfW, y, z - halfL));
        v.Add(new Vector3(halfW, y, z + halfL)); v.Add(new Vector3(-halfW, y, z + halfL));
        for (int i = 0; i < 4; i++) c.Add(col);
        t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b); t.Add(b + 3); t.Add(b + 2);
    }

    readonly Dictionary<int, Material> queueMats = new Dictionary<int, Material>();

    GameObject MakeObject(string name, List<Vector3> v, List<Color> c, List<int> t, int queue)
    {
        var mesh = new Mesh(); mesh.SetVertices(v); mesh.SetColors(c); mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        if (!queueMats.TryGetValue(queue, out var mat))
        {
            mat = queue == sharedMat.renderQueue ? sharedMat : GameVisuals.MakeMaterial(Color.white, queue);
            queueMats[queue] = mat;
        }
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    // -------------------------------------------------------------------------------------
    // Arbres : bosquets + rangées le long des allées (comme au Parc de Bruxelles)
    // -------------------------------------------------------------------------------------

    void SpawnTrees(int zone, int count)
    {
        var placed = new List<Vector3>();
        for (int i = 0; i < count * 6 && placed.Count < count; i++)
        {
            if (!RandomLawn(zone, out Vector3 p)) break;
            if (AlleyDistance(new Vector2(p.x, p.z)) == 1 && Random.value < 0.7f) continue; // pas collé à l'allée
            bool tooClose = false;
            foreach (var q in placed) if (GameVisuals.FlatDistance(p, q) < 0.026f) { tooClose = true; break; }
            if (tooClose) continue;
            placed.Add(p);

            float r = Random.Range(0.011f, 0.019f);
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            Disc(v, c, t, new Vector3(r * 0.3f, 0f, -r * 0.3f), r * 1.05f, r * 1.05f, new Color(0.05f, 0.18f, 0.05f, 0.55f), 16); // ombre
            Color dark = new Color(0.05f, Random.Range(0.28f, 0.36f), 0.06f), mid = new Color(0.12f, Random.Range(0.45f, 0.55f), 0.10f);
            Disc(v, c, t, new Vector3(0f, 0.0005f, 0f), r, r, dark, 16);
            for (int k = 0; k < 4; k++)
            {
                float a = k * Mathf.PI / 2f + Random.value, rr = r * Random.Range(0.45f, 0.6f);
                Disc(v, c, t, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r * 0.35f + Vector3.up * 0.001f, rr, rr, mid, 12);
            }
            Disc(v, c, t, new Vector3(-r * 0.25f, 0.0015f, r * 0.25f), r * 0.3f, r * 0.3f, new Color(0.38f, 0.72f, 0.22f), 10); // lumière
            var go = MakeObject("Arbre", v, c, t, 2991);
            go.transform.position = p + Vector3.up * 0.002f;
            trees.Add(new Tree { t = go.transform, basePos = go.transform.position, phase = Random.value * 10f });
        }
    }

    // -------------------------------------------------------------------------------------
    // Lapins
    // -------------------------------------------------------------------------------------

    void SpawnRabbit()
    {
        int zone = Random.value < 0.6f ? 0 : 1;
        if (!RandomLawn(zone, out Vector3 p) && !RandomLawn(0, out p)) return;
        Color[] fur = { new Color(0.97f, 0.97f, 0.94f), new Color(0.55f, 0.40f, 0.28f), new Color(0.62f, 0.60f, 0.57f) };
        Color col = fur[Random.Range(0, fur.Length)];
        var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
        Disc(v, c, t, Vector3.zero, 0.008f, 0.012f, col);                                  // corps
        Disc(v, c, t, new Vector3(0f, 0.0004f, 0.012f), 0.0055f, 0.0055f, col * 0.93f);   // tête
        for (int s = -1; s <= 1; s += 2) Disc(v, c, t, new Vector3(s * 0.0028f, 0.0008f, 0.020f), 0.0018f, 0.0055f, col * 0.82f, 8); // oreilles
        Disc(v, c, t, new Vector3(0f, 0.0004f, -0.012f), 0.003f, 0.003f, Color.white, 8);  // queue
        var go = MakeObject("Lapin", v, c, t, 2995);
        go.transform.position = p + Vector3.up * 0.004f;
        go.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        rabbits.Add(new Rabbit { t = go.transform, from = go.transform.position, to = go.transform.position, wait = Random.Range(0f, 2f) });
    }

    void UpdateRabbit(Rabbit r, float dt)
    {
        Vector3 threat = Vector3.zero; bool danger = false;
        if (panic) { threat = panicOrigin; danger = true; }
        else if (game.GodzillaPlaced && GameVisuals.FlatDistance(game.GodzillaPosition, r.t.position) < 0.3f) { threat = game.GodzillaPosition; danger = true; }

        if (r.hopT < 1f)
        {
            r.hopT += dt / (r.fleeing ? 0.18f : 0.28f);
            float k = Mathf.Clamp01(r.hopT);
            r.t.position = Vector3.Lerp(r.from, r.to, k);
            float s = 1f + 0.35f * Mathf.Sin(k * Mathf.PI); // le saut « grossit » vu du dessus
            r.t.localScale = new Vector3(s, 1f, s);
            return;
        }
        r.t.localScale = Vector3.one;
        r.wait -= dt;
        if (r.wait > 0f && !danger) return;

        // Prochain saut : au hasard, ou le plus loin possible du danger, toujours sur la pelouse
        Vector3 best = r.t.position; float bestScore = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            float a = Random.value * Mathf.PI * 2f, d = danger ? Random.Range(0.04f, 0.07f) : Random.Range(0.02f, 0.045f);
            Vector3 c = r.t.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * d;
            if (!panic && !IsLawn(c)) continue; // pendant l'incendie, les lapins quittent le parc
            float score = danger ? GameVisuals.FlatDistance(c, threat) : Random.value;
            if (score > bestScore) { bestScore = score; best = c; }
        }
        r.from = r.t.position; r.to = best; r.hopT = 0f; r.fleeing = danger;
        Vector3 dir = best - r.t.position; dir.y = 0f;
        if (dir.sqrMagnitude > 1e-6f) r.t.rotation = Quaternion.LookRotation(dir);
        r.wait = danger ? 0.05f : Random.Range(0.6f, 2.8f);
    }

    // -------------------------------------------------------------------------------------
    // Voitures : uniquement dans les rues, jamais dans les parcs
    // -------------------------------------------------------------------------------------

    void BuildCarNetwork()
    {
        int n = grid.Width * grid.Height;
        carOk = new bool[n];
        Vector3[] around = { Vector3.zero, Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
        for (int i = 0; i < n; i++)
        {
            if (!grid.IsWalkable(i)) continue;
            Vector3 p = grid.CellCenter(i);
            // Marge d'1,5 case autour des parcs : les voitures longent le parc sans y entrer
            bool green = false;
            foreach (var d in around) if (ZoneOf(p + d * cs * 1.5f) >= 0) { green = true; break; }
            carOk[i] = !green;
            if (carOk[i]) carCells.Add(i);
        }
    }

    bool CarAllowed(int cell) => carOk[cell];

    void SpawnCar()
    {
        if (carCells.Count == 0) return;
        Color[] paint = { new Color(0.85f, 0.12f, 0.1f), Color.white, new Color(0.95f, 0.8f, 0.1f), new Color(0.12f, 0.12f, 0.12f),
                          new Color(0.15f, 0.55f, 0.2f), new Color(0.6f, 0.6f, 0.62f), new Color(0.9f, 0.45f, 0.1f) };
        Color col = paint[Random.Range(0, paint.Length)];
        var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
        Rect(v, c, t, 0.0065f, 0.012f, 0f, 0f, col);                                        // carrosserie
        Rect(v, c, t, 0.0055f, 0.003f, 0.0055f, 0.0004f, new Color(0.1f, 0.1f, 0.12f));    // pare-brise
        Rect(v, c, t, 0.005f, 0.0045f, -0.001f, 0.0008f, col * 0.85f + Color.white * 0.1f); // toit
        var go = MakeObject("Voiture", v, c, t, 2997);
        go.transform.position = grid.CellCenter(carCells[Random.Range(0, carCells.Count)], 0.003f);

        var car = new Car { t = go.transform, speed = carSpeed * Random.Range(0.8f, 1.2f) };
        cars.Add(car);
        Reroute(car);
    }

    void Reroute(Car car)
    {
        if (carCells.Count == 0) return;
        int start = CellAt(new Vector2(car.t.position.x, car.t.position.z));
        if (start < 0 || !carOk[start]) start = carCells[Random.Range(0, carCells.Count)];
        for (int tries = 0; tries < 6; tries++)
        {
            int goal = carCells[Random.Range(0, carCells.Count)];
            Vector3 gp = grid.CellCenter(goal);
            if (panic && GameVisuals.FlatDistance(gp, panicOrigin) < GameVisuals.FlatDistance(car.t.position, panicOrigin) + 0.5f) continue;
            var path = AStar.FindPath(grid, start, goal, CarAllowed);
            if (path == null || path.Count < 2) continue;
            car.path.Clear();
            if (GameVisuals.FlatDistance(grid.CellCenter(start), car.t.position) > cs * 2f) car.t.position = grid.CellCenter(start, 0.003f);
            for (int i = 1; i < path.Count; i += 3) car.path.Add(grid.CellCenter(path[i], 0.003f)); // 1 case sur 3 : plus fluide
            car.path.Add(grid.CellCenter(path[path.Count - 1], 0.003f));
            car.next = 0;
            return;
        }
        car.path.Clear();
    }

    void UpdateCar(Car car, float dt)
    {
        // Recalcul limité à 2 fois par seconde (évite de lancer A* à chaque image si la voiture est coincée)
        car.retry -= dt;
        bool blocked = car.next < car.path.Count && !panic && game.GodzillaPlaced
                       && GameVisuals.FlatDistance(car.path[car.next], game.GodzillaPosition) < game.godzillaRadius + 0.05f;
        if (car.next >= car.path.Count || blocked) // arrivée, ou Godzilla barre la route : demi-tour
        {
            if (car.retry <= 0f) { car.retry = 0.5f; Reroute(car); }
            return;
        }

        float move = car.speed * (panic ? 2.2f : 1f) * dt;
        while (move > 0f && car.next < car.path.Count)
        {
            Vector3 target = car.path[car.next];
            Vector3 d = target - car.t.position; d.y = 0f;
            float len = d.magnitude;
            if (len < 1e-4f) { car.next++; continue; }
            car.t.rotation = Quaternion.Slerp(car.t.rotation, Quaternion.LookRotation(d), Mathf.Clamp01(dt * 10f));
            if (len <= move) { car.t.position = target; move -= len; car.next++; }
            else { car.t.position += d / len * move; move = 0f; }
        }
    }

    // -------------------------------------------------------------------------------------
    // Toits (couleur par bâtiment + texture), routes (asphalte), eau
    // -------------------------------------------------------------------------------------

    void TextureCity()
    {
        worldShader = Shader.Find("GodzillaRoyale/TextureMonde");
        if (worldShader == null) { Debug.LogWarning("Shader GodzillaRoyale/TextureMonde introuvable : toits non texturés."); return; }
        Texture2D roofTex = NoiseTexture(0.80f, 1.08f, true), asphaltTex = NoiseTexture(0.85f, 1.12f, false);

        foreach (var r in FindObjectsOfType<Renderer>())
        {
            if (r.transform.IsChildOf(transform)) continue;
            var shared = r.sharedMaterials;
            int roof = -1; bool asphalt = false;
            for (int k = 0; k < shared.Length; k++)
            {
                if (shared[k] == null) continue;
                if (shared[k].name.StartsWith("ROOF")) roof = k;
                if (shared[k].name.StartsWith("ASPHALT")) asphalt = true;
            }
            if (roof < 0 && !asphalt) continue;

            var mats = r.materials; // copies propres à cet objet (le modèle d'origine n'est pas modifié)
            for (int k = 0; k < mats.Length; k++)
            {
                bool isRoof = k == roof, isAsphalt = shared[k] != null && shared[k].name.StartsWith("ASPHALT");
                if (!isRoof && !isAsphalt) continue;
                originalShaders.Add(mats[k].shader);
                retextured.Add(mats[k]);
                mats[k].shader = worldShader;
                mats[k].SetColor("_Color", isRoof ? Color.white : new Color(0.45f, 0.45f, 0.45f));
                mats[k].SetTexture("_MainTex", isRoof ? roofTex : asphaltTex);
                mats[k].SetFloat("_Scale", isRoof ? 14f : 30f);
                mats[k].SetFloat("_Detail", isRoof ? 0.7f : 0.6f);
                mats[k].SetFloat("_UseVertexColor", isRoof ? 1f : 0f);
            }
            if (roof >= 0) ColorRoofs(r, roof);
        }
    }

    /// Une couleur par bâtiment : les triangles de toit reliés entre eux forment un bâtiment.
    void ColorRoofs(Renderer r, int sub)
    {
        var mf = r.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) return;
        var mesh = mf.mesh; // copie
        var v = mesh.vertices;
        var tri = mesh.GetTriangles(sub);
        var parent = new int[v.Length];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
        for (int i = 0; i + 2 < tri.Length; i += 3)
        {
            int a = Find(tri[i]);
            parent[Find(tri[i + 1])] = a;
            parent[Find(tri[i + 2])] = a;
        }
        // Toits bruxellois : ardoise, zinc, tuiles rouges/brunes, toits plats, quelques cuivres verdis
        // (pas de gris ardoise : la webcam le voit BLEU et ça gêne la détection de Godzilla)
        Color[] palette = {
            new Color(0.72f, 0.40f, 0.28f), new Color(0.66f, 0.36f, 0.26f), new Color(0.56f, 0.33f, 0.25f),
            new Color(0.70f, 0.66f, 0.58f), new Color(0.62f, 0.56f, 0.46f), new Color(0.50f, 0.40f, 0.32f),
            new Color(0.78f, 0.55f, 0.38f), new Color(0.42f, 0.60f, 0.40f) };
        var cols = new Color[v.Length];
        for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
        foreach (int i in tri)
        {
            uint hsh = (uint)Find(i) * 2654435761u;
            float shade = 0.92f + 0.16f * ((hsh >> 8) % 100) / 100f;
            cols[i] = palette[(int)(hsh % (uint)palette.Length)] * shade;
        }
        mesh.colors = cols;
    }

    static Texture2D NoiseTexture(float lo, float hi, bool seams)
    {
        const int N = 128;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x * 2f * Mathf.PI / N, v = y * 2f * Mathf.PI / N;
                // bruit tuilable : sinus de périodes entières + grain
                float n = 0.5f + 0.2f * Mathf.Sin(u * 3 + v * 2) + 0.12f * Mathf.Sin(u * 7 - v * 5) + Random.Range(-0.18f, 0.18f);
                if (seams && y % 16 == 0) n -= 0.35f; // joints (rangées de tuiles / bandes de zinc)
                float k = Mathf.Lerp(lo, hi, Mathf.Clamp01(n));
                px[y * N + x] = new Color(k, k, k, 1f);
            }
        tex.SetPixels(px); tex.Apply(true);
        return tex;
    }

    void CollectWater()
    {
        foreach (var r in FindObjectsOfType<Renderer>())
        {
            bool has = false;
            foreach (var m in r.sharedMaterials) if (m != null && m.name.StartsWith("WATER")) has = true;
            if (!has) continue;
            foreach (var m in r.materials)
                if (m.name.StartsWith("WATER") && m.HasProperty("_Color"))
                {
                    // Eau des bassins en vert d'eau sombre au lieu de bleu : le bleu était ignoré par la
                    // détection (Godzilla posé dessus n'était pas vu) et pouvait la tromper.
                    var orig = m.color;
                    m.color = new Color(0.22f, 0.42f, 0.32f, orig.a);
                    water.Add(m); waterBase.Add(m.color); waterOrig.Add(orig);
                }
        }
    }

    // -------------------------------------------------------------------------------------

    void Update()
    {
        if (!lifeOn || root == null) return;
        float dt = Time.deltaTime, t = Time.time;

        foreach (var tr in trees)
        {
            float s = 1f + 0.03f * Mathf.Sin(t * 1.3f + tr.phase);
            tr.t.localScale = new Vector3(s, 1f, s);
            tr.t.position = tr.basePos + new Vector3(0.0015f * Mathf.Sin(t * 0.9f + tr.phase), 0f, 0.001f * Mathf.Sin(t * 1.1f + tr.phase * 2f));
        }
        foreach (var r in rabbits) UpdateRabbit(r, dt);
        foreach (var c in cars) UpdateCar(c, dt);

        // Eau : légère ondulation de luminosité (couleur d'origine conservée, jamais plus bleue)
        for (int i = 0; i < water.Count; i++)
            water[i].color = waterBase[i] * (1f + 0.06f * Mathf.Sin(t * 1.7f + i));
    }
}
