using UnityEngine;

/// Zone bloquée par Godzilla : un cercle rouge projeté autour de la pièce.
/// Pour l'instant la position vient de la souris (tests à la maison) ;
/// plus tard elle viendra de la détection webcam de la pièce physique.
public class GodzillaBlocker : MonoBehaviour
{
    public float radius = 0.06f;

    const float Lift = 0.004f;
    const float RingFactor = 1.15f; // contour un peu plus grand que la pièce

    LineRenderer ring;
    GameObject fill;
    float meshRadius; // rayon avec lequel le disque a été créé

    public bool IsPlaced { get; private set; }
    public Vector3 Position => transform.position;

    public void Init(float r)
    {
        radius = r;
        meshRadius = r;
        // « Projecteur de scène » : disque BLANC sous la pièce, dessiné par-dessus tout le reste
        // (chemin de l'IA, traces...). Ainsi la pièce est toujours éclairée pareil et la webcam
        // voit sa vraie couleur ; avant, le rouge, le chemin jaune ou la carte projetés dessus
        // changeaient sa couleur et la détection la perdait sans arrêt.
        fill = GameVisuals.MakeDisc("Zone Godzilla", transform, radius * 0.9f, new Color(1f, 1f, 1f, 0.85f), 3030);
        // Contour rouge juste autour de la pièce (pas dessus)
        ring = GameVisuals.MakeLine("Contour Godzilla", transform, 0.008f, Color.red, 3031);
        Hide();
    }

    public void Place(Vector3 p, float groundY)
    {
        transform.position = new Vector3(p.x, groundY + Lift, p.z);
        GameVisuals.SetCircle(ring, transform.position, radius * RingFactor);
        fill.SetActive(true);
        ring.enabled = true;
        IsPlaced = true;
    }

    /// Change la taille de la zone (tableau des réglages).
    public void SetRadius(float r)
    {
        radius = r;
        if (fill != null && meshRadius > 0f) fill.transform.localScale = new Vector3(r / meshRadius, 1f, r / meshRadius);
        if (IsPlaced) GameVisuals.SetCircle(ring, transform.position, radius * RingFactor);
    }

    public void Hide()
    {
        IsPlaced = false;
        if (fill != null) fill.SetActive(false);
        if (ring != null) ring.enabled = false;
    }
}
