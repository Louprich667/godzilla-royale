using System.Collections.Generic;
using UnityEngine;

/// Petits outils d'affichage pour le jeu projeté : disques, lignes, cercles, et conversion
/// d'un point de l'écran (souris) en point sur la carte.
/// Tout est dessiné à plat sur le sol de la carte, pour tomber sur les rues de la maquette.
public static class GameVisuals
{
    /// Matériau d'une couleur unie, sans éclairage (bien visible une fois projeté).
    /// renderQueue : ordre de dessin (plus grand = dessiné par-dessus).
    public static Material MakeMaterial(Color color, int renderQueue)
    {
        // Calques du jeu (file >= 3000) : dessinés par-dessus les bâtiments (cercle Godzilla sur un toit…)
        Shader sh = renderQueue >= 3000 ? Shader.Find("GodzillaRoyale/OverlayAlways") : null;
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Hidden/Internal-Colored");
        var mat = new Material(sh) { color = color, renderQueue = renderQueue };
        return mat;
    }

    /// Disque plein horizontal (plan XZ), centré sur l'objet créé.
    public static GameObject MakeDisc(string name, Transform parent, float radius, Color color, int renderQueue, int segments = 40)
    {
        var verts = new Vector3[segments + 1];
        var tris = new int[segments * 3];
        verts[0] = Vector3.zero;
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            verts[i + 1] = new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            tris[3 * i] = 0;
            tris[3 * i + 1] = 1 + (i + 1) % segments;
            tris[3 * i + 2] = 1 + i;
        }
        var mesh = new Mesh { vertices = verts, triangles = tris };
        mesh.RecalculateBounds();

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = MakeMaterial(color, renderQueue);
        return go;
    }

    /// Tas de DÉBRIS (là où Godzilla est passé) : une trace de brûlure aux bords irréguliers
    /// et des morceaux de béton / pierre / brique éparpillés, dans un seul maillage coloré.
    public static GameObject MakeRubble(string name, Transform parent, float radius, int renderQueue)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();

        // Trace de brûlure (sombre, transparente, bord irrégulier)
        const int n = 28;
        verts.Add(Vector3.zero); cols.Add(new Color(0.07f, 0.05f, 0.04f, 0.6f));
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n, r = radius * Random.Range(0.7f, 1.05f);
            verts.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            cols.Add(new Color(0.07f, 0.05f, 0.04f, 0.15f));
        }
        for (int i = 0; i < n; i++) { tris.Add(0); tris.Add(1 + (i + 1) % n); tris.Add(1 + i); }

        // Morceaux (polygones irréguliers, plus nombreux au centre)
        Color[] palette =
        {
            new Color(0.62f, 0.60f, 0.56f), new Color(0.45f, 0.44f, 0.42f), new Color(0.32f, 0.31f, 0.30f),
            new Color(0.55f, 0.42f, 0.30f), new Color(0.62f, 0.28f, 0.18f), new Color(0.75f, 0.72f, 0.66f)
        };
        int chunks = Mathf.RoundToInt(22 * radius / 0.06f);
        for (int c = 0; c < chunks; c++)
        {
            float a0 = Random.value * Mathf.PI * 2f, d = radius * 0.85f * Mathf.Sqrt(Random.value);
            var center = new Vector3(Mathf.Cos(a0) * d, 0.0005f * (c + 1), Mathf.Sin(a0) * d);
            float size = radius * Random.Range(0.08f, 0.26f) * (1.2f - 0.5f * d / radius);
            int k = Random.Range(4, 7);
            Color col = palette[Random.Range(0, palette.Length)];
            int baseIndex = verts.Count;
            verts.Add(center); cols.Add(col);
            float rot = Random.value * Mathf.PI * 2f;
            for (int i = 0; i < k; i++)
            {
                float a = rot + i * Mathf.PI * 2f / k + Random.Range(-0.3f, 0.3f), r = size * Random.Range(0.6f, 1.2f);
                verts.Add(center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
                cols.Add(col * Random.Range(0.8f, 1.1f)); // léger relief
            }
            for (int i = 0; i < k; i++) { tris.Add(baseIndex); tris.Add(baseIndex + 1 + (i + 1) % k); tris.Add(baseIndex + 1 + i); }
        }

        var mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = MakeMaterial(Color.white, renderQueue);
        return go;
    }

    public static LineRenderer MakeLine(string name, Transform parent, float width, Color color, int renderQueue)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.widthMultiplier = width;
        lr.numCornerVertices = 2;
        lr.numCapVertices = 2;
        lr.sharedMaterial = MakeMaterial(Color.white, renderQueue);
        lr.startColor = lr.endColor = color;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.positionCount = 0;
        return lr;
    }

    public static void SetCircle(LineRenderer lr, Vector3 center, float radius, int segments = 48)
    {
        lr.loop = true;
        lr.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            lr.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }
    }

    /// Distance horizontale (on ignore la hauteur).
    public static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// Point de la carte (plan y = groundY) sous un point de l'écran.
    /// Utilise la VRAIE matrice de projection de la caméra, donc tient compte de la
    /// déformation appliquée par ProjectionCalibrator : un clic tombe au bon endroit sur la maquette.
    public static bool ScreenToGround(Camera cam, Vector2 screen, float groundY, out Vector3 point)
    {
        point = Vector3.zero;
        if (cam == null) return false;
        Rect r = cam.pixelRect;
        float x = (screen.x - r.x) / r.width * 2f - 1f;
        float y = (screen.y - r.y) / r.height * 2f - 1f;

        Matrix4x4 inv = (cam.projectionMatrix * cam.worldToCameraMatrix).inverse;
        Vector4 a = inv * new Vector4(x, y, -1f, 1f);
        Vector4 b = inv * new Vector4(x, y, 1f, 1f);
        if (Mathf.Abs(a.w) < 1e-9f || Mathf.Abs(b.w) < 1e-9f) return false;
        Vector3 p0 = (Vector3)a / a.w, p1 = (Vector3)b / b.w;

        Vector3 dir = p1 - p0;
        if (Mathf.Abs(dir.y) < 1e-9f) return false;
        float t = (groundY - p0.y) / dir.y;
        if (t < 0f) return false;
        point = p0 + dir * t;
        return true;
    }
}
