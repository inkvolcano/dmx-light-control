using System.Runtime.CompilerServices;

namespace DmxLicht.Core.Effects;

/// <summary>
/// The same numbers as <c>new Random(seed)</c> (.NET's seeded generator, Knuth's subtractive method), without
/// allocating. The random effects make one per lamp per frame: with <see cref="Random"/> that was a new object and
/// a 56-number array each time (~370 bytes per lamp, 40 times a second), which a Raspberry Pi notices. The numbers
/// must stay exactly the same: the effects look like they did in version 1.4 (see the golden frames).
/// Setting up a seed is most of the work, and an effect asks for the same seeds frame after frame (a step lasts many
/// frames), so the last set-ups are kept per thread.
/// </summary>
public struct SeededRandom
{
    [InlineArray(56)]
    struct Table { int e; }

    Table seeds;
    int inext, inextp;

    struct Entry { public int Seed; public bool Used; public Table Seeds; }
    [ThreadStatic] static Entry[] cache;

    public SeededRandom(int seed)
    {
        Entry[] c = cache ??= new Entry[256];
        ref Entry e = ref c[(int)((uint)(seed * -1640531535) >> 24)];
        if (e.Used && e.Seed == seed) seeds = e.Seeds;
        else
        {
            Init(seed);
            e.Seeds = seeds;
            e.Seed = seed;
            e.Used = true;
        }
        inext = 0;
        inextp = 21;
    }

    void Init(int seed)
    {
        const int MSeed = 161803398;
        int subtraction = seed == int.MinValue ? int.MaxValue : Math.Abs(seed);
        int mj = MSeed - subtraction;
        seeds[55] = mj;
        int mk = 1, ii = 0;
        for (int i = 1; i < 55; i++)
        {
            if ((ii += 21) >= 55) ii -= 55;
            seeds[ii] = mk;
            mk = mj - mk;
            if (mk < 0) mk += int.MaxValue;
            mj = seeds[ii];
        }
        for (int k = 1; k < 5; k++)
            for (int i = 1; i < 56; i++)
            {
                int n = i + 30;
                if (n >= 55) n -= 55;
                seeds[i] -= seeds[1 + n];
                if (seeds[i] < 0) seeds[i] += int.MaxValue;
            }
    }

    int InternalSample()
    {
        int a = inext, b = inextp;
        if (++a >= 56) a = 1;
        if (++b >= 56) b = 1;
        int v = seeds[a] - seeds[b];
        if (v == int.MaxValue) v--;
        if (v < 0) v += int.MaxValue;
        seeds[a] = v;
        inext = a;
        inextp = b;
        return v;
    }

    double Sample() => InternalSample() * (1.0 / int.MaxValue);

    /// <summary>As <see cref="Random.NextDouble"/>: 0 &lt;= x &lt; 1.</summary>
    public double NextDouble() => Sample();

    /// <summary>As <see cref="Random.Next(int)"/>: 0 &lt;= x &lt; <paramref name="max"/>.</summary>
    public int Next(int max) => (int)(Sample() * max);

    /// <summary>As <see cref="Random.Next(int, int)"/> (for ranges that fit in an int, as all effects use).</summary>
    public int Next(int min, int max) => (int)(Sample() * ((long)max - min)) + min;
}
