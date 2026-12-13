"""Génère les voix du jeu avec les voix neurales Microsoft (edge-tts, connexion Internet requise).

Les fichiers MP3 vont dans Assets/Resources/Voix/ : Unity les charge automatiquement (GameVoice.cs).
Le NOM du fichier sert d'identifiant dans le code : ne pas le changer.

Utilisation (depuis le dossier du projet) :
    python Outils/generer_voix.py
    python Outils/generer_voix.py --voix fr-FR-RemyMultilingualNeural --vitesse +15% --hauteur +8Hz
Pour changer une phrase : modifier PHRASES ci-dessous puis relancer.
(Ancienne version hors ligne, voix Windows plus robotiques : Outils/generer_voix.ps1)
"""
import argparse
import asyncio
import os

import edge_tts
import edge_tts.communicate as _comm


# edge-tts déclare toujours le texte en anglais (xml:lang='en-US') : une voix « Multilingual »
# lit alors les phrases courtes avec un autre accent / timbre. On force le français.
def _mkssml_fr(tc, escaped_text):
    if isinstance(escaped_text, bytes):
        escaped_text = escaped_text.decode("utf-8")
    return ("<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='fr-FR'>"
            f"<voice name='{tc.voice}'>"
            f"<prosody pitch='{tc.pitch}' rate='{tc.rate}' volume='{tc.volume}'>{escaped_text}</prosody>"
            "</voice></speak>")


_comm.mkssml = _mkssml_fr

# Chaque annonce a plusieurs variantes : le jeu en tire une au hasard (jamais deux fois la
# même de suite) pour éviter la répétition. Fichiers : <id>.mp3 (1 variante) ou <id>__<n>.mp3.
PHRASES = {
    "debut": ["C'est parti ! L'IA se met en route vers l'ISIB !",
              "Que la partie commence ! L'IA fonce vers l'ISIB !",
              "Attention, l'IA démarre ! Arrête-la avant l'ISIB !",
              "C'est l'heure du duel ! Godzilla contre l'IA !"],
    "tour_ia": ["Au tour de l'IA !", "L'IA avance !", "À l'IA de jouer !",
                "L'IA se remet en route !", "Voyons ce que l'IA va faire !"],
    "temps_ecoule": ["Temps écoulé ! Au tour de l'IA !", "Fin du chrono ! L'IA reprend la main !",
                     "C'est terminé pour toi ! L'IA avance !", "Le temps est écoulé !"],
    "tour_joueur": ["À toi de jouer ! Place Godzilla !", "C'est ton tour ! Bloque-lui la route !",
                    "À toi ! Où vas-tu placer Godzilla ?", "Godzilla, c'est à toi !",
                    "Ton tour ! Coupe-lui le chemin !", "Vas-y, déplace Godzilla !"],
    "5": ["Cinq !"], "4": ["Quatre !"], "3": ["Trois !"], "2": ["Deux !"], "1": ["Un !"],
    "trop_pres_ia": ["Trop près de l'IA ! Tu ne peux pas l'écraser !", "Hé ! Pas sur l'IA !",
                     "Recule un peu, tu es collé à l'IA !"],
    "trop_pres_isib": ["Trop près de l'ISIB ! Tu ne peux pas le bloquer !", "Interdit de bloquer l'ISIB !",
                       "Pas si près de l'ISIB !"],
    "detour": ["Bien joué ! L'IA doit faire un détour !", "Pas mal ! Elle doit contourner !",
               "Tu gères ! L'IA fait un détour !", "Joli coup ! Son chemin est plus long !",
               "Excellent ! L'IA est ralentie !", "Bien vu ! Elle doit changer de route !"],
    "ia_coincee": ["L'IA est coincée ! Termine ton tour pour gagner !",
                   "Plus aucune issue pour l'IA ! Valide ton tour !", "Elle est piégée ! Termine ton tour !"],
    "ia_proche": ["Attention ! L'IA est presque arrivée à l'ISIB !", "Danger ! L'IA est tout près du but !",
                  "Vite ! L'IA approche de l'ISIB !", "Dernière chance ! L'IA est à deux pas de l'ISIB !"],
    "victoire": ["Godzilla a gagné ! Il s'en va détruire la ville !",
                 "Victoire de Godzilla ! Il part détruire la ville !",
                 "L'IA est encerclée ! Godzilla a gagné et s'en va tout détruire !"],
    "chrono_victoire": ["Fin du chrono ! L'IA n'a pas atteint l'ISIB, Godzilla a gagné !",
                        "Temps écoulé ! Godzilla a tenu bon, il s'en va détruire la ville !"],
    "chrono_defaite": ["Fin du chrono ! Godzilla n'a pas réussi à encercler l'IA, l'IA a gagné !",
                       "Temps écoulé ! L'IA a gagné, Godzilla rentre chez lui !"],
    "defaite": ["L'IA a gagné ! Godzilla abandonne et rentre chez lui !",
                "Victoire de l'IA ! Godzilla abandonne et rentre chez lui !",
                "L'IA a atteint l'ISIB ! Godzilla abandonne et rentre chez lui !"],
}

ICI = os.path.dirname(os.path.abspath(__file__))
SORTIE = os.path.join(os.path.dirname(ICI), "Assets", "Resources", "Voix")


async def main(voix, vitesse, hauteur, seulement=None):
    os.makedirs(SORTIE, exist_ok=True)
    fichiers = {}
    for ident, textes in PHRASES.items():
        for i, texte in enumerate(textes, 1):
            nom = ident if len(textes) == 1 else f"{ident}__{i}"
            fichiers[nom] = texte
    # Supprime les sons qui ne font plus partie de la liste (anciennes phrases, anciens WAV...)
    for f in os.listdir(SORTIE):
        base, ext = f.split(".", 1)
        if base not in fichiers or not ext.startswith("mp3"):
            os.remove(os.path.join(SORTIE, f))
    for nom, texte in fichiers.items():
        if seulement and nom.split("__")[0] not in seulement:
            continue
        await edge_tts.Communicate(texte, voix, rate=vitesse, pitch=hauteur).save(os.path.join(SORTIE, nom + ".mp3"))
        print(f"{nom:18} {texte}")
    print(f"Voix {voix} : {len(fichiers)} fichiers dans {SORTIE}")


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--voix", default="fr-FR-RemyMultilingualNeural")
    p.add_argument("--vitesse", default="+12%")
    p.add_argument("--hauteur", default="+6Hz")
    p.add_argument("--seulement", nargs="*", help="ne régénérer que ces annonces (ex : victoire defaite)")
    a = p.parse_args()
    asyncio.run(main(a.voix, a.vitesse, a.hauteur, a.seulement))
