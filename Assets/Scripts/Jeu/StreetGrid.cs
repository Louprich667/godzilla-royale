using System.Collections.Generic;
using UnityEngine;

/// Grille de navigation des RUES, construite automatiquement à partir du maillage "road" de la carte.
///
/// PRINCIPE
///  La carte est découpée en petites cases carrées (cellSize). Une case est "marchable" si une
///  partie de la route du modèle 3D passe dedans. Pour le savoir, on teste plusieurs points
///  dans chaque case (3 × 3) : si l'un d'eux tombe dans un triangle de la route, la case est marchable.
///  Mais par endroits la route du modèle passe SOUS un bâtiment (passages, gare…). On lit donc
///  aussi la hauteur des bâtiments (objet "MainMap") : une case dont le centre est sur un
///  bâtiment est interdite. L'IA ne peut ainsi jamais traverser un immeuble.
///  On ne garde ensuite que le plus grand réseau connecté (les petits morceaux isolés sont retirés).
///  Chaque case est un nœud du graphe ; elle est reliée à ses 8 voisines (graphe implicite).
///
///  Les cases "bloquées" (Godzilla, décombres) sont temporairement interdites à l'IA.
public class StreetGrid : MonoBehaviour
{
    [Tooltip("Maillage des routes. Laisser vide : il est trouvé tout seul (objet dont le nom commence par 'road_').")]
    public MeshFilter roadMesh;

    [Tooltip("Taille d'une case (unités Unity). 0.012 ≈ 3 mm sur la vraie maquette.")]
    public float cellSize = 0.012f;

    [Tooltip("Maillage des bâtiments. Laisser vide : il est trouvé tout seul (objet dont le nom commence par 'MainMap').")]
    public MeshFilter buildingsMesh;

    [Tooltip("Hauteur au-dessus du sol à partir de laquelle on considère qu'on est sur un bâtiment (unités Unity)")]
    public float buildingHeightThreshold = 0.008f;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public float GroundY { get; private set; }
    public int WalkableCount { get; private set; }
    public bool IsBuilt => walkable != null;

    bool[] walkable;
    bool[] blocked;
    float originX, originZ; // coin (x, z) de la case (0, 0)

    GameObject debugQuad;
    Texture2D debugTex;

    // -------------------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------------------

    /// Construit la grille. Retourne false (avec un message dans la Console) en cas de problème.
    public bool Build()
    {
        if (roadMesh == null) roadMesh = FindRoadMesh();
        if (roadMesh == null || roadMesh.sharedMesh == null)
        {
            Debug.LogError("StreetGrid : maillage des routes introuvable (objet 'road_...' dans la carte).");
            return false;
        }
        Mesh mesh = roadMesh.sharedMesh;
        if (!mesh.isReadable)
        {
            Debug.LogError("StreetGrid : le maillage des routes n'est pas lisible. Dans la fenêtre Project, " +
                           "clique sur mapRedoneVHOME2, onglet Model, coche 'Read/Write', puis Apply.");
            return false;
        }

        // Sommets en coordonnées monde
        Vector3[] v = mesh.vertices;
        int[] tris = mesh.triangles;
        Matrix4x4 m = roadMesh.transform.localToWorldMatrix;
        var w = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++) w[i] = m.MultiplyPoint3x4(v[i]);

        Bounds b = roadMesh.GetComponent<Renderer>().bounds;
        GroundY = b.max.y;
        originX = b.min.x - cellSize;
        originZ = b.min.z - cellSize;
        Width = Mathf.CeilToInt(b.size.x / cellSize) + 3;
        Height = Mathf.CeilToInt(b.size.z / cellSize) + 3;
        walkable = new bool[Width * Height];
        blocked = new bool[Width * Height];

        // Rasterisation : 3 × 3 points de test par case
        const int sub = 3;
        float step = cellSize / sub;
        for (int k = 0; k + 2 < tris.Length; k += 3)
        {
            Vector3 a = w[tris[k]], bb = w[tris[k + 1]], c = w[tris[k + 2]];
            Vector3 n = Vector3.Cross(bb - a, c - a);
            if (n.sqrMagnitude < 1e-16f || Mathf.Abs(n.y) < 0.3f * n.magnitude) continue; // face verticale : ignorée

            float minX = Mathf.Min(a.x, Mathf.Min(bb.x, c.x)), maxX = Mathf.Max(a.x, Mathf.Max(bb.x, c.x));
            float minZ = Mathf.Min(a.z, Mathf.Min(bb.z, c.z)), maxZ = Mathf.Max(a.z, Mathf.Max(bb.z, c.z));
            int sx0 = Mathf.Max(0, Mathf.FloorToInt((minX - originX) / step));
            int sx1 = Mathf.Min(Width * sub - 1, Mathf.FloorToInt((maxX - originX) / step));
            int sz0 = Mathf.Max(0, Mathf.FloorToInt((minZ - originZ) / step));
            int sz1 = Mathf.Min(Height * sub - 1, Mathf.FloorToInt((maxZ - originZ) / step));

            for (int sz = sz0; sz <= sz1; sz++)
                for (int sx = sx0; sx <= sx1; sx++)
                {
                    float px = originX + (sx + 0.5f) * step;
                    float pz = originZ + (sz + 0.5f) * step;
                    if (InTriangleXZ(px, pz, a, bb, c))
                        walkable[Index(sx / sub, sz / sub)] = true;
                }
        }

        RemoveCellsUnderBuildings();
        KeepLargestComponent();
        if (WalkableCount == 0)
        {
            Debug.LogError("StreetGrid : aucune case marchable trouvée.");
            return false;
        }
        Debug.Log($"StreetGrid : grille {Width} × {Height}, {WalkableCount} cases de rue (case = {cellSize} unité).");
        return true;
    }

    static MeshFilter FindRoadMesh() => FindMeshByPrefix("road_");

    static MeshFilter FindMeshByPrefix(string prefix)
    {
        foreach (var mf in FindObjectsOfType<MeshFilter>())
            if (mf.name.StartsWith(prefix)) return mf;
        return null;
    }

    /// Interdit les cases dont le CENTRE est sur un bâtiment (surface plus haute que le sol).
    void RemoveCellsUnderBuildings()
    {
        if (buildingsMesh == null) buildingsMesh = FindMeshByPrefix("MainMap");
        if (buildingsMesh == null || buildingsMesh.sharedMesh == null || !buildingsMesh.sharedMesh.isReadable)
        {
            Debug.LogWarning("StreetGrid : maillage des bâtiments (MainMap) introuvable ou illisible : " +
                             "l'IA pourrait traverser quelques bâtiments.");
            return;
        }

        Mesh mesh = buildingsMesh.sharedMesh;
        Vector3[] v = mesh.vertices;
        int[] tris = mesh.triangles;
        Matrix4x4 m = buildingsMesh.transform.localToWorldMatrix;
        var w = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++) w[i] = m.MultiplyPoint3x4(v[i]);

        // Hauteur la plus haute de la carte au centre de chaque case
        var top = new float[Width * Height];
        for (int i = 0; i < top.Length; i++) top[i] = float.MinValue;

        for (int k = 0; k + 2 < tris.Length; k += 3)
        {
            Vector3 a = w[tris[k]], b = w[tris[k + 1]], c = w[tris[k + 2]];
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-16f || Mathf.Abs(n.y) < 0.3f * n.magnitude) continue; // murs ignorés

            float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z)), maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
            int x0 = Mathf.Max(0, Mathf.CeilToInt((minX - originX) / cellSize - 0.5f));
            int x1 = Mathf.Min(Width - 1, Mathf.FloorToInt((maxX - originX) / cellSize - 0.5f));
            int y0 = Mathf.Max(0, Mathf.CeilToInt((minZ - originZ) / cellSize - 0.5f));
            int y1 = Mathf.Min(Height - 1, Mathf.FloorToInt((maxZ - originZ) / cellSize - 0.5f));

            float d = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
            if (Mathf.Abs(d) < 1e-14f) continue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int idx = Index(x, y);
                    if (!walkable[idx]) continue; // seules les cases de rue nous intéressent
                    float px = originX + (x + 0.5f) * cellSize, pz = originZ + (y + 0.5f) * cellSize;
                    float l1 = ((px - a.x) * (c.z - a.z) - (c.x - a.x) * (pz - a.z)) / d;
                    float l2 = ((b.x - a.x) * (pz - a.z) - (px - a.x) * (b.z - a.z)) / d;
                    if (l1 < -1e-6f || l2 < -1e-6f || l1 + l2 > 1f + 1e-6f) continue;
                    float h = a.y + l1 * (b.y - a.y) + l2 * (c.y - a.y);
                    if (h > top[idx]) top[idx] = h;
                }
        }

        int removed = 0;
        for (int i = 0; i < walkable.Length; i++)
            if (walkable[i] && top[i] > GroundY + buildingHeightThreshold) { walkable[i] = false; removed++; }
        Debug.Log($"StreetGrid : {removed} cases de route retirées car sous un bâtiment.");
    }

    static bool InTriangleXZ(float px, float pz, Vector3 a, Vector3 b, Vector3 c)
    {
        float d = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
        if (Mathf.Abs(d) < 1e-14f) return false;
        float l1 = ((px - a.x) * (c.z - a.z) - (c.x - a.x) * (pz - a.z)) / d;
        float l2 = ((b.x - a.x) * (pz - a.z) - (px - a.x) * (b.z - a.z)) / d;
        return l1 >= -1e-6f && l2 >= -1e-6f && l1 + l2 <= 1f + 1e-6f;
    }

    /// Ne garde que le plus grand ensemble de cases reliées entre elles (parcours en largeur).
    void KeepLargestComponent()
    {
        var label = new int[walkable.Length];
        for (int i = 0; i < label.Length; i++) label[i] = -1;
        var queue = new Queue<int>();
        int bestLabel = -1, bestSize = 0, current = 0;

        for (int start = 0; start < walkable.Length; start++)
        {
            if (!walkable[start] || label[start] >= 0) continue;
            int size = 0;
            label[start] = current;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int idx = queue.Dequeue();
                size++;
                int x = idx % Width, y = idx / Width;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (!InBounds(nx, ny)) continue;
                        int ni = Index(nx, ny);
                        if (walkable[ni] && label[ni] < 0) { label[ni] = current; queue.Enqueue(ni); }
                    }
            }
            if (size > bestSize) { bestSize = size; bestLabel = current; }
            current++;
        }

        for (int i = 0; i < walkable.Length; i++) walkable[i] = walkable[i] && label[i] == bestLabel;
        WalkableCount = bestSize;
    }

    // -------------------------------------------------------------------------------------
    // Accès
    // -------------------------------------------------------------------------------------

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    public int Index(int x, int y) => y * Width + x;
    public int X(int index) => index % Width;
    public int Y(int index) => index / Width;

    public bool IsWalkable(int index) => walkable[index];
    /// Marchable ET pas bloqué : l'IA peut y passer.
    public bool IsPassable(int index) => walkable[index] && !blocked[index];

    public Vector3 CellCenter(int index, float heightOffset = 0f) =>
        new Vector3(originX + (X(index) + 0.5f) * cellSize, GroundY + heightOffset, originZ + (Y(index) + 0.5f) * cellSize);

    /// Case marchable la plus proche d'un point (recherche sur toute la grille, à appeler rarement).
    public int NearestWalkable(Vector3 p)
    {
        int cx = Mathf.FloorToInt((p.x - originX) / cellSize);
        int cy = Mathf.FloorToInt((p.z - originZ) / cellSize);
        if (InBounds(cx, cy) && walkable[Index(cx, cy)]) return Index(cx, cy);

        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < walkable.Length; i++)
        {
            if (!walkable[i]) continue;
            float dx = X(i) - cx, dy = Y(i) - cy;
            float d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    public List<int> AllWalkable()
    {
        var list = new List<int>(WalkableCount);
        for (int i = 0; i < walkable.Length; i++) if (walkable[i]) list.Add(i);
        return list;
    }

    /// Bloque toutes les cases dont le centre est dans l'un des cercles (centre, rayon) donnés.
    public void SetBlockedZones(List<Vector3> centers, List<float> radii)
    {
        System.Array.Clear(blocked, 0, blocked.Length);
        for (int z = 0; z < centers.Count; z++)
        {
            Vector3 c = centers[z];
            float r = radii[z];
            int x0 = Mathf.FloorToInt((c.x - r - originX) / cellSize), x1 = Mathf.FloorToInt((c.x + r - originX) / cellSize);
            int y0 = Mathf.FloorToInt((c.z - r - originZ) / cellSize), y1 = Mathf.FloorToInt((c.z + r - originZ) / cellSize);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!InBounds(x, y)) continue;
                    float px = originX + (x + 0.5f) * cellSize - c.x;
                    float pz = originZ + (y + 0.5f) * cellSize - c.z;
                    if (px * px + pz * pz <= r * r) blocked[Index(x, y)] = true;
                }
        }
        if (debugQuad != null && debugQuad.activeSelf) RefreshDebugTexture();
    }

    // -------------------------------------------------------------------------------------
    // Affichage de contrôle (touche G) : cases de rue en cyan, cases bloquées en rouge
    // -------------------------------------------------------------------------------------

    public bool DebugVisible => debugQuad != null && debugQuad.activeSelf;

    public void SetDebugVisible(bool visible)
    {
        if (!IsBuilt) return;
        if (debugQuad == null)
        {
            debugTex = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            float x0 = originX, z0 = originZ, x1 = originX + Width * cellSize, z1 = originZ + Height * cellSize;
            float y = GroundY + 0.001f;
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1) },
                uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            debugQuad = new GameObject("Grille (debug)");
            debugQuad.transform.SetParent(transform, false);
            debugQuad.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mat = GameVisuals.MakeMaterial(Color.white, 2999);
            mat.mainTexture = debugTex;
            debugQuad.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
        debugQuad.SetActive(visible);
        if (visible) RefreshDebugTexture();
    }

    void RefreshDebugTexture()
    {
        var px = new Color32[Width * Height];
        for (int i = 0; i < px.Length; i++)
        {
            if (!walkable[i]) px[i] = new Color32(0, 0, 0, 0);
            else if (blocked[i]) px[i] = new Color32(255, 0, 0, 160);
            else px[i] = new Color32(0, 255, 255, 110);
        }
        debugTex.SetPixels32(px);
        debugTex.Apply();
    }
}
