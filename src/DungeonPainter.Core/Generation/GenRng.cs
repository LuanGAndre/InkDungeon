namespace DungeonPainter.Core.Generation;

/// <summary>
/// Sorteador próprio (SplitMix64): o mesmo resultado em qualquer versão do .NET, com uma sequência
/// separada para cada etapa. Assim mudar as armadilhas não muda o desenho das salas.
/// </summary>
internal sealed class GenRng
{
    private ulong _state;

    private GenRng(ulong state) => _state = state;

    public static GenRng Stream(int seed, string name, int attempt = 0)
    {
        // FNV-1a: string.GetHashCode muda a cada execução e não serve aqui.
        var h = 14695981039346656037UL;
        foreach (var c in name)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        return new GenRng(Mix(h ^ ((ulong)(uint)seed * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)attempt << 40)));
    }

    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public ulong NextU64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        return Mix(_state);
    }

    /// <summary>Em [0, 1).</summary>
    public double NextDouble() => (NextU64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Em [0, count).</summary>
    public int Next(int count) => count <= 1 ? 0 : (int)(NextDouble() * count);

    /// <summary>Em [min, max], os dois incluídos.</summary>
    public int Between(int min, int max) => max <= min ? min : min + Next(max - min + 1);

    public double Uniform(double a, double b) => a + (b - a) * NextDouble();

    public bool Chance(double p) => NextDouble() < p;

    public bool Coin() => (NextU64() & 1) != 0;

    /// <summary>2,3 vira 2 ou 3 (30% de chance de 3): a média fica certa.</summary>
    public int Round(double value)
    {
        var floor = (int)Math.Floor(value);
        return floor + (Chance(value - floor) ? 1 : 0);
    }

    public T Pick<T>(IReadOnlyList<T> list) => list[Next(list.Count)];

    public T Weighted<T>(IReadOnlyList<(T Item, double Weight)> options)
    {
        var total = 0.0;
        foreach (var (_, w) in options) total += w;
        var roll = NextDouble() * total;
        foreach (var (item, w) in options)
        {
            roll -= w;
            if (roll < 0) return item;
        }
        return options[^1].Item;
    }

    public void Shuffle<T>(IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
