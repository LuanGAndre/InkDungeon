using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

public class RoomTrapTests
{
    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 30).Select(s => new object[] { s });

    private static IEnumerable<Point> Cells(Dungeon d) =>
        from y in Enumerable.Range(0, d.Height)
        from x in Enumerable.Range(0, d.Width)
        select new Point(x, y);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void SalasRecebemDeUmaATresArmadilhasMenosAEntrada(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed, new GeneratorOptions { RoomTrapChance = 1 });

        foreach (var room in dungeon.Rooms)
        {
            var traps = Cells(dungeon).Count(p => room.Contains(p) && dungeon[p] == Tile.Trap);
            if (room.Contains(dungeon.Entrance)) Assert.Equal(0, traps);
            else Assert.InRange(traps, 1, 3);
        }
        Assert.Equal(Tile.Exit, dungeon[dungeon.Exit]);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void LigarAsArmadilhasDeSalaNaoMudaORestoDoMapa(int seed)
    {
        var without = DungeonGenerator.Generate(seed);
        var with = DungeonGenerator.Generate(seed, new GeneratorOptions { RoomTrapChance = 1 });

        foreach (var p in Cells(without))
        {
            if (without[p] == with[p]) continue;
            Assert.Equal((Tile.Floor, Tile.Trap), (without[p], with[p]));
        }
    }

    [Fact]
    public void ArmadilhaNaSalaFicaSobreOPisoDaSala()
    {
        var dungeon = DungeonGenerator.Generate(42, new GeneratorOptions { RoomTrapChance = 1, TrapChance = 0.2 });
        var inRoom = Cells(dungeon).First(p => dungeon[p] == Tile.Trap && dungeon.IsRoomGround(p.X, p.Y));
        var inCorridor = Cells(dungeon).First(p => dungeon[p] == Tile.Trap && !dungeon.IsRoomGround(p.X, p.Y));

        using var stream = new MemoryStream();
        PngRenderer.Save(dungeon, stream, 32);
        using var image = SKBitmap.Decode(stream.ToArray());

        // Nas cores chapadas: piso de sala e de corredor são tons diferentes. O canto não tem o X.
        Assert.Equal(new SKColor(214, 203, 180), image.GetPixel(inRoom.X * 32 + 1, inRoom.Y * 32 + 16));
        Assert.Equal(new SKColor(190, 180, 160), image.GetPixel(inCorridor.X * 32 + 1, inCorridor.Y * 32 + 16));
    }
}
