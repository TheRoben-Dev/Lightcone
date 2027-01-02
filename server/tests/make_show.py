"""Three episodes' worth of sound for the intro test: the same title song at another moment in each, and the
same end song. Everything in between is different. Usage: make_show.py <folder>  -> 1.wav, 2.wav, 3.wav"""
import array, math, random, sys, wave

RATE = 11025
SINE = [math.sin(2 * math.pi * i / 1024) for i in range(1024)]


def tune(seed, seconds):
    """Music nobody else has: two voices, a new note four times a second."""
    rng, out = random.Random(seed), array.array("h")
    a = b = 0.0
    for _ in range(int(seconds * 4)):
        da, db = (110 * 2 ** (rng.randrange(40) / 12) * 1024 / RATE for _ in range(2))
        for _ in range(RATE // 4):
            a, b = a + da, b + db
            out.append(int(6000 * (SINE[int(a) & 1023] + SINE[int(b) & 1023] + 0.4 * SINE[int(2 * a) & 1023])))
    return out


theme, end = tune(1, 30), tune(2, 25)
for n, start in enumerate((15, 35, 60), 1):
    with wave.open(f"{sys.argv[1]}/{n}.wav", "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE)
        for part in (tune(10 + n, start), theme, tune(20 + n, 270 - start), end, tune(30 + n, 3)):
            w.writeframes(part.tobytes())
