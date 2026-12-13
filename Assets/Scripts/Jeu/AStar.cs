using System.Collections.Generic;
using UnityEngine;

/// Recherche du plus court chemin A* sur la grille des rues (StreetGrid).
///
/// PRINCIPE
///  - Chaque case est un nœud, reliée à ses 8 voisines. Coût d'un pas : 1 en ligne droite,
///    √2 en diagonale. Une diagonale n'est permise que si les 2 cases qu'elle longe sont libres
///    (on ne coupe pas le coin d'un bâtiment).
///  - g(n) = coût réel depuis le départ ; h(n) = estimation du coût restant (distance "octile",
///    exacte sur une grille vide, donc jamais trop grande : A* trouve le chemin optimal).
///  - On explore toujours la case de plus petit f = g + h (file de priorité = tas binaire).
public static class AStar
{
    const float Diag = 1.41421356f;

    /// Retourne la liste des cases du départ à l'arrivée (incluses), ou null s'il n'y a aucun chemin.
    /// La case de départ est acceptée même si elle est bloquée (l'IA est déjà dessus).
    public static List<int> FindPath(StreetGrid grid, int start, int goal) => FindPath(grid, start, goal, null);

    /// Variante avec un filtre de cases en plus (ex. : les voitures décoratives n'entrent pas dans les parcs).
    public static List<int> FindPath(StreetGrid grid, int start, int goal, System.Func<int, bool> allowed)
    {
        if (grid == null || !grid.IsBuilt || start < 0 || goal < 0) return null;
        if (!grid.IsPassable(goal) || (allowed != null && !allowed(goal))) return null;
        if (start == goal) return new List<int> { start };

        int n = grid.Width * grid.Height;
        var gCost = new float[n];
        var parent = new int[n];
        var closed = new bool[n];
        for (int i = 0; i < n; i++) { gCost[i] = float.MaxValue; parent[i] = -1; }

        int gx = grid.X(goal), gy = grid.Y(goal);
        var open = new MinHeap(1024);
        gCost[start] = 0f;
        open.Push(Heuristic(grid.X(start), grid.Y(start), gx, gy), start);

        while (open.Count > 0)
        {
            int cur = open.Pop();
            if (closed[cur]) continue; // ancienne entrée, déjà traitée avec un meilleur coût
            if (cur == goal) return Rebuild(parent, goal);
            closed[cur] = true;

            int cx = grid.X(cur), cy = grid.Y(cur);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (!grid.InBounds(nx, ny)) continue;
                    int ni = grid.Index(nx, ny);
                    if (closed[ni] || !grid.IsPassable(ni) || (allowed != null && !allowed(ni))) continue;

                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && (!grid.IsPassable(grid.Index(cx + dx, cy)) || !grid.IsPassable(grid.Index(cx, cy + dy))))
                        continue;

                    float g = gCost[cur] + (diagonal ? Diag : 1f);
                    if (g < gCost[ni])
                    {
                        gCost[ni] = g;
                        parent[ni] = cur;
                        open.Push(g + Heuristic(nx, ny, gx, gy), ni);
                    }
                }
        }
        return null; // l'arrivée n'est pas atteignable
    }

    /// Distance "octile" : déplacements en 8 directions sans obstacle.
    static float Heuristic(int x, int y, int gx, int gy)
    {
        int dx = Mathf.Abs(x - gx), dy = Mathf.Abs(y - gy);
        return (dx + dy) + (Diag - 2f) * Mathf.Min(dx, dy);
    }

    static List<int> Rebuild(int[] parent, int goal)
    {
        var path = new List<int>();
        for (int c = goal; c >= 0; c = parent[c]) path.Add(c);
        path.Reverse();
        return path;
    }

    /// Tas binaire minimal (file de priorité) : Push et Pop en O(log n).
    class MinHeap
    {
        float[] keys;
        int[] values;
        public int Count { get; private set; }

        public MinHeap(int capacity) { keys = new float[capacity]; values = new int[capacity]; }

        public void Push(float key, int value)
        {
            if (Count == keys.Length)
            {
                System.Array.Resize(ref keys, Count * 2);
                System.Array.Resize(ref values, Count * 2);
            }
            int i = Count++;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (keys[p] <= key) break;
                keys[i] = keys[p]; values[i] = values[p];
                i = p;
            }
            keys[i] = key; values[i] = value;
        }

        public int Pop()
        {
            int top = values[0];
            Count--;
            float key = keys[Count];
            int value = values[Count];
            int i = 0;
            while (true)
            {
                int c = 2 * i + 1;
                if (c >= Count) break;
                if (c + 1 < Count && keys[c + 1] < keys[c]) c++;
                if (keys[c] >= key) break;
                keys[i] = keys[c]; values[i] = values[c];
                i = c;
            }
            if (Count > 0) { keys[i] = key; values[i] = value; }
            return top;
        }
    }
}
