"""Génère la musique et les bruitages du jeu (style rétro 8-bit), 100 % originaux et sans droits.

Sortie : Assets/Resources/Sons/  (chargés par GameMusic.cs)
    musique.wav      boucle de 25,6 s (150 BPM, la mineur, 16 mesures A B A B)
    jingle_victoire.wav, jingle_defaite.wav, rugissement.wav
Utilisation : python Outils/generer_sons.py
"""
import os
import wave

import numpy as np

SR = 44100
ICI = os.path.dirname(os.path.abspath(__file__))
SORTIE = os.path.join(os.path.dirname(ICI), "Assets", "Resources", "Sons")
rng = np.random.default_rng(7)


def freq(midi):
    return 440.0 * 2 ** ((midi - 69) / 12)


def env(n, attack=0.005, release=0.03, sustain=0.75, decay=0.08):
    t = np.arange(n) / SR
    e = np.full(n, sustain)
    a = t < attack
    e[a] = t[a] / attack
    d = (t >= attack) & (t < attack + decay)
    e[d] = 1 - (1 - sustain) * (t[d] - attack) / decay
    r = int(release * SR)
    if r > 0 and n > r:
        e[-r:] *= np.linspace(1, 0, r)
    return e


def square(f, dur, duty=0.25, vib=0.0):
    n = int(dur * SR)
    t = np.arange(n) / SR
    ph = np.cumsum(f * (1 + vib * np.sin(2 * np.pi * 6 * t)) / SR) % 1.0
    return np.where(ph < duty, 1.0, -1.0)


def triangle(f, dur):
    n = int(dur * SR)
    ph = (np.arange(n) * f / SR) % 1.0
    return 4 * np.abs(ph - 0.5) - 1


def noise(dur):
    return rng.uniform(-1, 1, int(dur * SR))


def add(buf, sig, start):
    i = int(start * SR)
    j = min(len(buf), i + len(sig))
    if j > i:
        buf[i:j] += sig[: j - i]


def save(name, sig, peak=0.85):
    sig = sig / max(1e-9, np.max(np.abs(sig))) * peak
    data = (sig * 32767).astype(np.int16)
    with wave.open(os.path.join(SORTIE, name), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(data.tobytes())
    print(f"{name:22} {len(sig) / SR:5.1f} s")


# ------------------------------------------------------------------------------------------
# Musique
# ------------------------------------------------------------------------------------------
def musique():
    bpm = 150
    beat = 60 / bpm
    e8 = beat / 2
    bar = beat * 4
    chords = {"Am": (57, [69, 72, 76]), "F": (53, [65, 69, 72]), "G": (55, [67, 71, 74]), "E": (52, [64, 68, 71])}
    prog = ["Am", "F", "G", "E"]
    # Mélodies (croches, None = silence)
    A = [[69, 72, 76, 81, 79, 76, 72, 76], [77, 76, 72, 69, 72, None, 77, None],
         [79, 77, 74, 71, 74, 79, 77, 74], [76, None, 80, None, 83, None, 80, 76]]
    B = [[81, None, 81, 79, 81, 84, 83, 81], [84, None, 81, None, 77, 79, 81, 84],
         [83, None, 79, None, 86, 84, 83, 79], [80, 83, 88, None, 86, 83, 80, 76]]
    sections = [A, B, A, B]
    total = bar * 16
    buf = np.zeros(int(total * SR) + SR)

    for s, sec in enumerate(sections):
        for b in range(4):
            t0 = (s * 4 + b) * bar
            root, tones = chords[prog[b]]
            # Basse : croches qui sautent d'octave
            for k in range(8):
                f = freq(root - 12 + (12 if k % 2 else 0))
                add(buf, triangle(f, e8 * 0.9) * env(int(e8 * 0.9 * SR), release=0.02) * 0.30, t0 + k * e8)
            # Arpège discret (doubles croches)
            for k in range(16):
                f = freq(tones[k % 3] + (12 if (k // 3) % 2 else 0))
                add(buf, square(f, e8 / 2 * 0.8, duty=0.125) * env(int(e8 / 2 * 0.8 * SR), decay=0.03, sustain=0.4) * 0.07,
                    t0 + k * e8 / 2)
            # Mélodie (une note suivie d'un silence est tenue deux croches)
            notes = sec[b]
            for k, m in enumerate(notes):
                if m is None:
                    continue
                d = e8 * (2 if k + 1 < len(notes) and notes[k + 1] is None else 1) * 0.92
                add(buf, square(freq(m), d, duty=0.25, vib=0.004) * env(int(d * SR)) * 0.20, t0 + k * e8)
            # Batterie : grosse caisse 1 et 3 (+ contretemps en partie B), caisse claire 2 et 4, charleston
            kicks = [0, 2] + ([2.5, 3.5] if sec is B else [])
            for kb in kicks:
                n = int(0.15 * SR)
                t = np.arange(n) / SR
                kick = np.sin(2 * np.pi * np.cumsum(150 * np.exp(-t * 25) + 45) / SR) * np.exp(-t * 18)
                add(buf, kick * 0.55, t0 + kb * beat)
            for sb in (1, 3):
                sn = noise(0.12) * np.exp(-np.arange(int(0.12 * SR)) / SR * 30)
                add(buf, sn * 0.22, t0 + sb * beat)
            for k in range(8):
                hh = noise(0.03) * np.exp(-np.arange(int(0.03 * SR)) / SR * 120)
                add(buf, np.diff(hh, prepend=0) * 0.05, t0 + k * e8)

    loop = buf[: int(total * SR)]
    # Petit fondu aux raccords pour une boucle sans clic
    f = int(0.004 * SR)
    loop[:f] *= np.linspace(0, 1, f)
    loop[-f:] *= np.linspace(1, 0, f)
    save("musique.wav", loop, peak=0.7)


# ------------------------------------------------------------------------------------------
# Jingles
# ------------------------------------------------------------------------------------------
def jingle_victoire():
    buf = np.zeros(int(2.4 * SR))
    t = 0.0
    for m in (60, 64, 67, 72, 76, 79):  # arpège montant rapide
        add(buf, square(freq(m + 12), 0.07, 0.25) * env(int(0.07 * SR), release=0.01) * 0.3, t)
        t += 0.075
    for m, d in ((79, 0.12), (84, 0.12)):
        add(buf, square(freq(m), d * 0.9, 0.25) * env(int(d * 0.9 * SR)) * 0.3, t)
        t += d
    # Accord final « ta-daa » avec vibrato
    for m in (84, 88, 91):
        add(buf, square(freq(m), 1.2, 0.25, vib=0.008) * env(int(1.2 * SR), release=0.4, sustain=0.8) * 0.18, t)
    add(buf, triangle(freq(48), 1.2) * env(int(1.2 * SR), release=0.4) * 0.35, t)
    # Étincelles
    for k in range(10):
        add(buf, square(freq(96 + (k % 3) * 4), 0.04, 0.5) * env(int(0.04 * SR), release=0.01) * 0.08, t + 0.08 * k)
    save("jingle_victoire.wav", buf)


def jingle_defaite():
    buf = np.zeros(int(2.6 * SR))
    t = 0.0
    for m, d in ((71, 0.32), (70, 0.32), (69, 0.32)):  # descente chromatique « wah wah wah »
        sig = square(freq(m), d * 0.9, 0.5) * 0.6 + triangle(freq(m), d * 0.9) * 0.6
        add(buf, sig * env(int(d * 0.9 * SR), attack=0.03, release=0.06) * 0.3, t)
        t += d
    # Dernière note longue qui glisse vers le bas, avec gros vibrato
    n = int(1.3 * SR)
    tt = np.arange(n) / SR
    f = freq(68) * (1 - 0.06 * tt / 1.3) * (1 + 0.02 * np.sin(2 * np.pi * 5 * tt))
    ph = np.cumsum(f / SR) % 1.0
    sig = np.where(ph < 0.5, 1.0, -1.0) * 0.6 + (4 * np.abs(ph - 0.5) - 1) * 0.6
    add(buf, sig * env(n, attack=0.03, release=0.5, sustain=0.9) * 0.3, t)
    save("jingle_defaite.wav", buf)


# ------------------------------------------------------------------------------------------
# Rugissement de monstre (synthétisé, original)
# ------------------------------------------------------------------------------------------
def rugissement():
    dur = 3.0
    n = int(dur * SR)
    t = np.arange(n) / SR
    # Contour : monte, crie, puis retombe en grondant
    contour = np.interp(t, [0, 0.35, 1.2, 2.2, 3.0], [0.55, 1.0, 1.15, 0.8, 0.5])
    out = np.zeros(n)
    for base, amp in ((70, 0.5), (140, 0.35), (420, 0.22), (630, 0.14)):  # voix grave + cri aigu
        f = base * contour * (1 + 0.03 * np.sin(2 * np.pi * 7 * t) + 0.02 * rng.standard_normal(n).cumsum() / np.sqrt(n))
        ph = np.cumsum(f / SR) % 1.0
        out += (2 * ph - 1) * amp  # dent de scie
    # Souffle rauque : bruit modulé par la fondamentale
    rough = noise(dur) * (0.5 + 0.5 * np.sin(2 * np.pi * np.cumsum(70 * contour / SR)))
    out += rough * 0.35
    # Grain : modulation rapide d'amplitude (« râle »)
    out *= 0.75 + 0.25 * np.sin(2 * np.pi * 28 * t)
    # Filtre passe-bas simple (moyenne glissante) puis saturation
    k = 6
    out = np.convolve(out, np.ones(k) / k, mode="same")
    out = np.tanh(out * 2.5)
    out *= env(n, attack=0.25, release=0.9, sustain=1.0, decay=0.01)
    # Écho grave (comme dans une ville)
    echo = np.zeros(n + int(0.18 * SR))
    echo[:n] += out
    echo[int(0.18 * SR):] += out * 0.35
    save("rugissement.wav", echo)


if __name__ == "__main__":
    os.makedirs(SORTIE, exist_ok=True)
    musique()
    jingle_victoire()
    jingle_defaite()
    rugissement()
