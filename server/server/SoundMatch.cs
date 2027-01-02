using System.Numerics;

namespace Lightcone.Web;

/// <param name="A">Where it starts in the first recording, in steps.</param>
/// <param name="B">The same in the second.</param>
public readonly record struct Shared(int A, int B, int Length);

/// <summary>
/// Finds the stretches two recordings have in common, such as a title song. A recording is a row of 32-bit sound
/// fingerprints, one for every <see cref="Step"/> seconds; the same sound gives (nearly) the same bits, whatever
/// it was encoded with. One is slid along the other, and where the bits agree for long enough, they match.
/// </summary>
public static class SoundMatch
{
    /// <summary>Seconds between two fingerprints (Chromaprint: 1365 samples at 11025 Hz).</summary>
    public const double Step = 1365.0 / 11025;
    /// <summary>A fingerprint hears about 2.6 seconds, and is alike as soon as a good part of them is. Measured.</summary>
    public const double Middle = 0.8;

    private const int Window = 16;          // two seconds
    private const int Alike = 7;            // of 32 bits wrong, on average, and still the same sound; unrelated sound has about 16
    private const int Gap = 16;             // a door slamming over the music doesn't cut it in two

    public static double Seconds(int step) => step * Step + Middle;

    /// <summary>Every stretch of at least <paramref name="least"/> seconds that both have.</summary>
    public static List<Shared> Find(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, double least, CancellationToken ct = default)
    {
        var need = Math.Max(Window, (int)(least / Step) - Window / 2);
        var found = new List<Shared>();
        var (flatA, flatB) = (Flat(a), Flat(b));
        var wrong = new int[Math.Min(a.Length, b.Length)];
        for (var shift = need - b.Length; shift <= a.Length - need; shift++)
        {
            ct.ThrowIfCancellationRequested();
            var (i0, j0) = (Math.Max(0, shift), Math.Max(0, -shift));
            var n = Math.Min(a.Length - i0, b.Length - j0);
            var sum = 0;
            var (from, to) = (-1, -1);   // the stretch being followed: the first and last step of it
            for (var k = 0; k < n; k++)
            {
                // Silence and held tones are alike everywhere and prove nothing: they neither help nor hurt.
                wrong[k] = flatA[i0 + k] && flatB[j0 + k] ? Alike : BitOperations.PopCount(a[i0 + k] ^ b[j0 + k]);
                sum += wrong[k] - (k >= Window ? wrong[k - Window] : 0);
                if (k < Window - 1)
                {
                    continue;
                }
                if (sum <= Alike * Window)
                {
                    from = from < 0 ? k - Window + 1 : from;
                    to = k;
                }
                else if (from >= 0 && k - to > Gap)
                {
                    Keep(from, to, flatA, flatB);
                    from = -1;
                }
            }
            if (from >= 0)
            {
                Keep(from, to, flatA, flatB);
            }

            void Keep(int s, int e, bool[] fa, bool[] fb)
            {
                while (s < e && !Sure(s))
                {
                    s++;
                }
                while (e > s && !Sure(e))
                {
                    e--;
                }
                if (e - s + 1 >= need)
                {
                    // A long held note gives the same answer a step to either side: the longest one stands.
                    var now = new Shared(i0 + s, j0 + s, e - s + 1);
                    var same = found.FindIndex(f => Math.Abs(f.A - f.B - now.A + now.B) <= 4 && f.A < now.A + now.Length && now.A < f.A + f.Length);
                    if (same < 0)
                    {
                        found.Add(now);
                    }
                    else if (found[same].Length < now.Length)
                    {
                        found[same] = now;
                    }
                }

                bool Sure(int k) => wrong[k] <= Alike && !(fa[i0 + k] && fb[j0 + k]);
            }
        }
        return found;
    }

    /// <summary>Steps in the middle of something that doesn't change: silence, mostly.</summary>
    private static bool[] Flat(ReadOnlySpan<uint> x)
    {
        var flat = new bool[x.Length];
        for (var i = 0; i < x.Length;)
        {
            var j = i + 1;
            while (j < x.Length && BitOperations.PopCount(x[j] ^ x[i]) <= 1)
            {
                j++;
            }
            if (j - i >= 6)
            {
                Array.Fill(flat, true, i, j - i);
            }
            i = j;
        }
        return flat;
    }

    /// <summary>
    /// What one episode shares with its neighbours: the longest stretch of a sensible length that enough of them
    /// have, in steps. A scene that is only repeated in one recap doesn't get the votes.
    /// </summary>
    public static (int From, int To)? Agree(IReadOnlyList<List<Shared>> perNeighbour, double most)
    {
        var all = perNeighbour.SelectMany((l, who) => l.Select(s => (Who: who, From: s.A, To: s.A + s.Length))).Where(s => (s.To - s.From) * Step <= most).ToList();
        var votes = perNeighbour.Count >= 3 ? 2 : 1;
        (int From, int To)? best = null;
        foreach (var c in all)
        {
            var with = all.Where(o => Overlap(o.From, o.To, c.From, c.To) >= 0.8).ToList();
            if (with.Select(o => o.Who).Distinct().Count() < votes)
            {
                continue;
            }
            var (from, to) = (Median(with.Select(o => o.From)), Median(with.Select(o => o.To)));
            if (best is not { } b || to - from > b.To - b.From)
            {
                best = (from, to);
            }
        }
        return best;
    }

    private static double Overlap(int a0, int a1, int b0, int b1) => Math.Max(0, Math.Min(a1, b1) - Math.Max(a0, b0)) / (double)(Math.Max(a1, b1) - Math.Min(a0, b0));
    private static int Median(IEnumerable<int> x) => x.Order().ToList() is var l ? l[l.Count / 2] : 0;
}
