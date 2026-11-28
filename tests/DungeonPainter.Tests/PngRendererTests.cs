using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

public class PngRendererTests
{
    private const int Cell = 64;

    /// <summary>Entrega a mesma imagem sintética para qualquer token; os testes não usam arte da FA.</summary>
    private sealed class FakeImages(byte[] png) : ITokenImageSource
    {
        public int Reads { get; private set; }

        public byte[] ReadImage(TokenInfo token)
        {
            Reads++;
            return png;
        }
    }

    private static byte[] MakePng(int side, Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(side, side, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            draw(canvas);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] Square(int side, int margin, SKColor color) => MakePng(side, canvas =>
    {
        using var paint = new SKPaint { Color = color };
        canvas.DrawRect(SKRect.Create(margin, margin, side - 2 * margin, side - 2 * margin), paint);
    });

    private static SKBitmap Render(Dungeon dungeon, IReadOnlyList<PlacedCreature>? creatures = null, ITokenImageSource? images = null)
    {
        using var stream = new MemoryStream();
        PngRenderer.Save(dungeon, stream, Cell, creatures, images);
        return SKBitmap.Decode(stream.ToArray());
    }

    /// <summary>Uma criatura no primeiro piso da primeira sala em que há folga em volta.</summary>
    private static (Dungeon, PlacedCreature) Scene(string fileName)
    {
        var dungeon = DungeonGenerator.Generate(42);
        var room = dungeon.Rooms.First(r => r.Width >= 4 && r.Height >= 4);
        var token = TokenNameParser.Parse("Creatures/Teste/" + fileName);
        return (dungeon, new PlacedCreature(token, room.X + 1, room.Y + 1));
    }

    private static List<Point> ChangedPixels(SKBitmap before, SKBitmap after) =>
        (from y in Enumerable.Range(0, before.Height)
         from x in Enumerable.Range(0, before.Width)
         where before.GetPixel(x, y) != after.GetPixel(x, y)
         select new Point(x, y)).ToList();

    [Theory]
    // Imagem de 400 px = 1 célula; de 1200 px = 3 células centradas numa área 1x1.
    [InlineData("Alvo_A1_Medium_01.png", 400, 1, 0)]
    [InlineData("Alvo_A1_Medium_Scale300_01.png", 1200, 3, -1)]
    [InlineData("Alvo_A1_Large_01.png", 800, 2, 0)]
    [InlineData("Alvo_A1_Large_Scale200_01.png", 1600, 4, -1)]
    public void ArteTemOTamanhoDaImagemEFicaCentradaNaArea(string file, int pixels, int drawnCells, int offsetCells)
    {
        var (dungeon, creature) = Scene(file);
        using var plain = Render(dungeon);
        using var withToken = Render(dungeon, [creature], new FakeImages(Square(pixels, 0, SKColors.Magenta)));

        var changed = ChangedPixels(plain, withToken);

        Assert.Equal((creature.X + offsetCells) * Cell, changed.Min(p => p.X));
        Assert.Equal((creature.Y + offsetCells) * Cell, changed.Min(p => p.Y));
        Assert.Equal((creature.X + offsetCells + drawnCells) * Cell - 1, changed.Max(p => p.X));
        Assert.Equal((creature.Y + offsetCells + drawnCells) * Cell - 1, changed.Max(p => p.Y));
    }

    [Fact]
    public void TransparenciaDeixaOPisoAparecer()
    {
        var (dungeon, creature) = Scene("Alvo_A1_01.png");
        using var plain = Render(dungeon);
        // Quadrado opaco no meio, com um quarto de margem transparente de cada lado.
        using var withToken = Render(dungeon, [creature], new FakeImages(Square(400, 100, SKColors.Magenta)));

        int px = creature.X * Cell, py = creature.Y * Cell;
        Assert.Equal(plain.GetPixel(px + 4, py + 4), withToken.GetPixel(px + 4, py + 4));
        Assert.Equal(SKColors.Magenta, withToken.GetPixel(px + Cell / 2, py + Cell / 2));
    }

    [Fact]
    public void PixelSemiTransparenteMisturaComOPiso()
    {
        var (dungeon, creature) = Scene("Alvo_A1_01.png");
        using var plain = Render(dungeon);
        using var withToken = Render(dungeon, [creature], new FakeImages(Square(400, 0, SKColors.Black.WithAlpha(128))));

        int x = creature.X * Cell + Cell / 2, y = creature.Y * Cell + Cell / 2;
        var floor = plain.GetPixel(x, y);
        var mixed = withToken.GetPixel(x, y);

        Assert.InRange(mixed.Red, floor.Red / 2 - 2, floor.Red / 2 + 2);
        Assert.InRange(mixed.Blue, floor.Blue / 2 - 2, floor.Blue / 2 + 2);
        Assert.Equal(255, mixed.Alpha);
    }

    [Fact]
    public void ReducaoUsaTodosOsPixelsEmVezDeAmostrarAlguns()
    {
        var (dungeon, creature) = Scene("Alvo_A1_01.png");
        // Listras pretas e brancas de 2 px: reduzindo bem, o resultado é cinza uniforme.
        var stripes = MakePng(400, canvas =>
        {
            using var paint = new SKPaint { IsAntialias = false };
            for (var x = 0; x < 400; x += 2)
            {
                paint.Color = x % 4 == 0 ? SKColors.Black : SKColors.White;
                canvas.DrawRect(SKRect.Create(x, 0, 2, 400), paint);
            }
        });

        using var image = Render(dungeon, [creature], new FakeImages(stripes));

        for (var x = 8; x < Cell - 8; x++)
            Assert.InRange(image.GetPixel(creature.X * Cell + x, creature.Y * Cell + Cell / 2).Red, 100, 155);
    }

    [Fact]
    public void CadaImagemEhLidaUmaVezSo()
    {
        var (dungeon, creature) = Scene("Alvo_A1_01.png");
        var images = new FakeImages(Square(400, 0, SKColors.Magenta));

        using var image = Render(dungeon, [creature, creature with { X = creature.X + 1 }], images);

        Assert.Equal(1, images.Reads);
    }

    [Fact]
    public void ImagemCorrompidaDizQualTokenFalhou()
    {
        var (dungeon, creature) = Scene("Quebrado_A1_01.png");

        var error = Assert.Throws<InvalidDataException>(() => Render(dungeon, [creature], new FakeImages([1, 2, 3])));

        Assert.Contains("Quebrado_A1_01.png", error.Message);
    }

    [Fact]
    public void CriaturasSemFonteDeImagemSaoRecusadas()
    {
        var (dungeon, creature) = Scene("Alvo_A1_01.png");

        Assert.Throws<ArgumentNullException>(() => Render(dungeon, [creature]));
    }

    [Fact]
    public void CelulaPequenaDemaisOuImagemGiganteSaoRecusadas()
    {
        var dungeon = DungeonGenerator.Generate(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => PngRenderer.Save(dungeon, new MemoryStream(), 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => PngRenderer.Save(dungeon, new MemoryStream(), 100_000));
    }
}
