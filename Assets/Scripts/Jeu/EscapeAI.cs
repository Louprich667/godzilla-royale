using System.Collections.Generic;
using UnityEngine;

/// L'IA qui fuit vers l'ISIB : un pion lumineux qui suit le chemin calculé par A*.
/// Son chemin restant est dessiné en pointillé lumineux, pour que le joueur voie où elle va.
public class EscapeAI : MonoBehaviour
{
    public float speed = 0.08f;     // unités Unity par seconde
    public float radius = 0.025f;   // taille du pion

    const float Lift = 0.006f;      // hauteur au-dessus du sol (évite le scintillement)

    StreetGrid grid;
    LineRenderer pathLine;
    readonly List<Vector3> path = new List<Vector3>();
    int next;

    public bool HasPath => path.Count > 0;

    /// Afficher ou cacher le tracé jaune du chemin (mode « difficile » : le joueur doit deviner).
    public bool ShowPath
    {
        get => showPath;
        set { showPath = value; if (pathLine != null) pathLine.enabled = value; }
    }
    bool showPath = true;

    public void Init(StreetGrid g, Color color)
    {
        grid = g;
        GameVisuals.MakeDisc("Pion IA", transform, radius, color, 3010);
        GameVisuals.MakeDisc("Contour IA", transform, radius * 1.5f, new Color(0f, 0f, 0f, 0.6f), 3009);
        pathLine = GameVisuals.MakeLine("Chemin IA", transform.parent, 0.01f, new Color(color.r, color.g, color.b, 0.8f), 3005);
    }

    public void PlaceAt(int cell)
    {
        transform.position = grid.CellCenter(cell, Lift);
        ClearPath();
    }

    /// Case de la grille où se trouve l'IA.
    public int CurrentCell => grid.NearestWalkable(transform.position);

    public void SetPath(List<int> cells)
    {
        path.Clear();
        if (cells != null)
            for (int i = 1; i < cells.Count; i++) path.Add(grid.CellCenter(cells[i], Lift)); // [0] = case actuelle
        next = 0;
        RefreshLine();
    }

    public void ClearPath()
    {
        path.Clear();
        next = 0;
        RefreshLine();
    }

    /// Avance le long du chemin. Retourne true quand le bout du chemin est atteint.
    public bool Move(float dt)
    {
        float d = speed * dt;
        while (d > 0f && next < path.Count)
        {
            Vector3 cur = transform.position, target = path[next];
            float dist = Vector3.Distance(cur, target);
            if (dist <= d)
            {
                transform.position = target;
                d -= dist;
                next++;
            }
            else
            {
                transform.position = Vector3.MoveTowards(cur, target, d);
                d = 0f;
            }
        }
        RefreshLine();
        return next >= path.Count;
    }

    void RefreshLine()
    {
        if (pathLine == null) return;
        int remaining = path.Count - next;
        if (remaining <= 0) { pathLine.positionCount = 0; return; }
        pathLine.positionCount = remaining + 1;
        pathLine.SetPosition(0, transform.position);
        for (int i = 0; i < remaining; i++) pathLine.SetPosition(i + 1, path[next + i]);
    }
}
