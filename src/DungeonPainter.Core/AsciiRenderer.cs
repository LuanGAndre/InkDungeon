using System.Text;

namespace DungeonPainter.Core;

/// <summary>Desenha o mapa em texto, para ver no terminal ou colar num chat.</summary>
public static class AsciiRenderer
{
    public const string Legend = "# parede  . sala  : corredor  + porta  < entrada  > saída  $ tesouro  ^ armadilha";

    public static string Render(Dungeon dungeon)
    {
        var sb = new StringBuilder((dungeon.Width + 1) * dungeon.Height);
        for (var y = 0; y < dungeon.Height; y++)
        {
            for (var x = 0; x < dungeon.Width; x++)
                sb.Append(Glyph(dungeon, x, y));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static char Glyph(Dungeon dungeon, int x, int y) => dungeon[x, y] switch
    {
        Tile.Wall => dungeon.IsVisibleWall(x, y) ? '#' : ' ',
        Tile.Floor => '.',
        Tile.Corridor => ':',
        Tile.Door => '+',
        Tile.Entrance => '<',
        Tile.Exit => '>',
        Tile.Treasure => '$',
        Tile.Trap => '^',
        _ => '?',
    };
}
