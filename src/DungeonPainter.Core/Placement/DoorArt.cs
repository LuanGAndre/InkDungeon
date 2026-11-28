using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// A arte das portas da biblioteca Forgotten Adventures: a folha esticada de parede a parede (duas
/// espelhadas numa porta dupla; num portão, duas folhas grandes de madeira ou a grade levadiça), os batentes na cor da parede, a
/// soleira escura e uma sombra. Medidas em pixels da arte, com 200 por quadrado.
/// </summary>
internal static class DoorArt
{
    private const string Doors = "2|Structures/Building/Doors/";
    private const float ArtCell = 200;
    private const float AxisRow = 100;          // a linha da arte que fica sobre a linha da porta
    private const float LeafScale = 1.35f;      // as folhas saem mais grossas que na arte, para se lerem
    private const float LockOffset = 72;        // o bloco grosso, a partir do começo de cada trecho da grade
    private const float LockAnchor = 203;

    // Grade levadiça: o trecho sem a fechadura, que se repete sem emenda, e a fechadura.
    private static readonly SKRectI GateTile = new(36, 72, 131, 128);
    private static readonly SKRectI GateLock = new(186, 72, 220, 128);

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private sealed record Look(string Single, string Left, string Right, bool MirrorRight, string Gate);

    private static readonly Dictionary<string, Look> Looks = new(StringComparer.Ordinal)
    {
        ["Madeira reforçada"] = new("Wood_Dark_M", "Wood_Dark_M", "Wood_Dark_M", true, "Wood_Dark"),
        ["Madeira simples"] = new("Wood_Dark_I", "Wood_Dark_I", "Wood_Dark_I", true, "Wood_Dark"),
        ["Troncos"] = new("Wood_Dark_H", "Wood_Dark_H", "Wood_Dark_H", true, "Wood_Dark"),
        ["Metal"] = new("Metal_Gray_E2", "Metal_Gray_E2", "Metal_Gray_E3", false, "Metal_Gray"),
        ["Pedra"] = new("Stone_Earthy_E", "Stone_Earthy_E", "Stone_Earthy_E", true, "Metal_Gray"),
    };

    /// <summary>Os dois postes de um batente na imagem de 600 x 200, a escala e o recuo a partir da ponta.</summary>
    private sealed record Frame(string File, SKRectI Left, SKRectI Right, float Scale, double Inset)
    {
        public double HalfPost => Left.Width * Scale / ArtCell / 2;
    }

    private static readonly string[] StoneColors = ["Earthy", "Redrock", "Sandstone", "Slate", "Volcanic"];
    private static readonly string[] WoodColors = ["Ashen", "Dark", "Light", "Red", "Walnut"];

    private sealed record Leaf(string File, bool Mirror = false);

    /// <summary>Pinta a porta com a arte; false se não houver arte para ela (aí vale a cor chapada).</summary>
    public static bool TryPaint(PaintContext context, DoorPiece door)
    {
        if (context.Tileset is not { } tileset || tileset.Style?.Door == "Marcador simples") return false;
        var look = tileset.Style is { } style && Looks.TryGetValue(style.Door, out var known) ? known : null;
        var plain = tileset.ImageFor(Tile.Door);

        // A folha da aparência escolhida; sem ela, a imagem de porta do tileset (espelhada à direita).
        Leaf? Pick(string? id, bool mirror, bool mirrorPlain)
        {
            if (id is not null && context.ArtFile($"{Doors}Door_{id}_1x1.png") is { } file) return new Leaf(file, mirror);
            return plain is null ? null : new Leaf(plain, mirrorPlain);
        }

        string? gate = null;
        Leaf[] leaves;
        if (door.Form == DoorForm.Gate && look is not null && WideLeaf(tileset, look) is { } wide)
        {
            // Um vão largo numa porta de madeira: duas folhas grandes, uma espelhando a outra.
            leaves = [new Leaf(wide), new Leaf(wide, Mirror: true)];
        }
        else if (door.Form == DoorForm.Gate &&
            look is not null && context.ArtFile($"{Doors}Large_Doors/Portcullis_{look.Gate}_A_2x1.png") is { } grate)
        {
            gate = grate;
            leaves = [];
        }
        else if (door.Form is DoorForm.Double or DoorForm.Gate)
        {
            var left = Pick(look?.Left, false, false);
            var right = Pick(look?.Right, look?.MirrorRight ?? true, true);
            if (left is null || right is null) return false;
            leaves = [left, right];
        }
        else
        {
            if (Pick(look?.Single, false, false) is not { } single) return false;
            // Para que lado ficam as dobradiças: um sorteio fixo pelo lugar da porta.
            var flip = (PlacementContext.StableHash(context.Options.Seed, door.Chord.Middle, "dobradiça") & 1) != 0;
            leaves = [single with { Mirror = flip }];
        }

        Paint(context, door, leaves, gate);
        return true;
    }

    // Só as portas de madeira têm folha grande; metal e pedra (e a pasta sem ela) ficam com a grade. A
    // procura é pelo tileset, que não avisa de arte faltando: a grade é a reserva.
    private static string? WideLeaf(Tileset tileset, Look look) =>
        look.Gate.StartsWith("Wood", StringComparison.Ordinal)
            ? tileset.ArtFile($"{Doors}Large_Doors/Door_Large_{look.Gate}_A_2x1.png")
            : null;

    private static void Paint(PaintContext context, DoorPiece door, Leaf[] leaves, string? gate)
    {
        var canvas = context.Canvas;
        var tileset = context.Tileset!;
        float cell = context.Cell;
        var chord = door.Chord;
        var width = (float)(chord.Width * cell);
        var angle = (float)chord.AngleDeg;
        var start = context.Pixels(chord.A);
        var wooden = tileset.Style is { } style && MapCatalog.IsWoodenWall(tileset.WallKind?.Name ?? style.Wall);
        var wallHalf = (float)context.Options.WallHalf;
        var frame = FrameFor(tileset, wooden);

        // Os postes entram na parede sem passar mais de 0,15 da face de dentro.
        var inset = door.Place switch
        {
            DoorPlace.Loose or DoorPlace.Fence => 0,
            DoorPlace.InWall => 0.06,
            _ => Math.Max(frame.Inset, wallHalf - 0.15 + frame.HalfPost),
        };
        var from = (float)(Math.Min(inset, chord.Width / 4) * cell);
        var to = width - from;

        canvas.Save();
        canvas.Translate(start.X, start.Y);
        canvas.RotateDegrees(angle);
        if (door.Place == DoorPlace.InWall)
        {
            // Abre a parede onde a porta fica: um vão escuro da largura da faixa dela.
            using var gap = new SKPaint { IsAntialias = true, Color = new SKColor(22, 14, 9) };
            var half = (wallHalf + 0.02f) * cell;
            canvas.DrawRect(SKRect.Create(from, -half, to - from, 2 * half), gap);
        }
        Threshold(canvas, width, (wooden ? 0.30f : 0.34f) * cell, cell);
        canvas.Restore();

        // Folhas e batentes numa camada só, com uma sombra para o mesmo lado em todas as portas.
        var end = context.Pixels(chord.B);
        var bounds = new SKRect(
            Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
        bounds.Inflate(cell, cell);
        using var shadow = SKImageFilter.CreateDropShadow(
            cell * 0.03f, cell * 0.05f, cell * 0.035f, cell * 0.035f, new SKColor(0, 0, 0, 150));
        using var layer = new SKPaint { ImageFilter = shadow };
        canvas.SaveLayer(bounds, layer);
        canvas.Translate(start.X, start.Y);
        canvas.RotateDegrees(angle);

        if (gate is not null) Gate(canvas, context.Brush.Source(gate), from, to, cell);
        else if (leaves.Length == 2)
        {
            var middle = width / 2;
            DrawLeaf(canvas, context.Brush.Source(leaves[0].File), tileset, from, middle, leaves[0].Mirror, cell);
            DrawLeaf(canvas, context.Brush.Source(leaves[1].File), tileset, middle, to, leaves[1].Mirror, cell);
            using var split = new SKPaint
            {
                IsAntialias = true, Color = new SKColor(12, 8, 6, 235), StrokeWidth = Math.Max(1.5f, cell * 0.035f),
            };
            canvas.DrawLine(middle, -0.12f * cell, middle, 0.12f * cell, split);
        }
        else DrawLeaf(canvas, context.Brush.Source(leaves[0].File), tileset, from, to, leaves[0].Mirror, cell);

        if (context.ArtFile(frame.File) is { } frameFile)
        {
            var art = context.Brush.Source(frameFile);
            Post(canvas, art, frame.Left, frame.Scale, from, cell);
            Post(canvas, art, frame.Right, frame.Scale, to, cell);
        }
        else
        {
            PlainPost(canvas, from, (float)frame.HalfPost * cell, wooden, cell);
            PlainPost(canvas, to, (float)frame.HalfPost * cell, wooden, cell);
        }
        canvas.Restore();
    }

    /// <summary>Uma faixa escura e esfumada sob a porta, para ela se destacar de qualquer piso.</summary>
    private static void Threshold(SKCanvas canvas, float width, float thickness, float cell)
    {
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, cell * 0.025f);
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(14, 9, 6, 150), MaskFilter = blur };
        canvas.DrawRect(SKRect.Create(0, -thickness / 2, width, thickness), paint);
    }

    private static void DrawLeaf(
        SKCanvas canvas, SKImage art, Tileset tileset, float from, float to, bool mirror, float cell)
    {
        var height = art.Height / (float)tileset.PixelsPerCell * cell * LeafScale;
        canvas.Save();
        if (mirror) canvas.Scale(-1, 1, (from + to) / 2, 0);
        canvas.DrawImage(art, SKRect.Create(from, -height / 2, to - from, height), Smooth);
        canvas.Restore();
    }

    /// <summary>A grade levadiça: o trecho repetido um número inteiro de vezes, com a fechadura no meio.</summary>
    private static void Gate(SKCanvas canvas, SKImage art, float from, float to, float cell)
    {
        var scale = LeafScale * cell / ArtCell;
        var count = Math.Max(1, (int)Math.Round((to - from) / (GateTile.Width * scale)));
        var period = (to - from) / count;
        var stretch = period / GateTile.Width;
        var top = -(AxisRow - GateTile.Top) * scale;
        var bottom = (GateTile.Bottom - AxisRow) * scale;

        using (var tile = art.Subset(GateTile))
        using (var shader = SKShader.CreateImage(
                   tile, SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, Smooth,
                   SKMatrix.CreateScaleTranslation(stretch, scale, from, top)))
        using (var paint = new SKPaint { IsAntialias = true, Shader = shader })
            canvas.DrawRect(new SKRect(from, top, to, bottom), paint);

        var middle = (from + to) / 2;
        var lockAt = Enumerable.Range(0, count)
            .Select(k => from + (k + LockOffset / GateTile.Width) * period)
            .MinBy(t => Math.Abs(t - middle));
        var target = new SKRect(
            lockAt - (LockAnchor - GateLock.Left) * stretch, top,
            lockAt + (GateLock.Right - LockAnchor) * stretch, bottom);
        canvas.DrawImage(art, GateLock, target, Smooth);
    }

    private static void Post(SKCanvas canvas, SKImage art, SKRectI source, float scale, float at, float cell)
    {
        var k = scale * cell / ArtCell;
        var half = source.Width / 2f * k;
        canvas.DrawImage(
            art, source,
            new SKRect(at - half, -(AxisRow - source.Top) * k, at + half, (source.Bottom - AxisRow) * k), Smooth);
    }

    /// <summary>Sem a arte do batente, um poste liso na cor da parede.</summary>
    private static void PlainPost(SKCanvas canvas, float at, float half, bool wooden, float cell)
    {
        var box = new SKRect(at - half, -0.17f * cell, at + half, 0.17f * cell);
        using var fill = new SKPaint
        {
            IsAntialias = true, Color = wooden ? new SKColor(92, 62, 38) : new SKColor(116, 108, 98),
        };
        using var edge = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, cell * 0.03f),
            Color = FlatPalette.Edge,
        };
        canvas.DrawRect(box, fill);
        canvas.DrawRect(box, edge);
    }

    /// <summary>O batente na cor da parede escolhida; uma cor que a pasta não tem vira a mais comum.</summary>
    private static Frame FrameFor(Tileset tileset, bool wooden)
    {
        var color = tileset.WallColor?.Id.Split('_') ?? [];
        string Color(string[] known, string fallback) => known.FirstOrDefault(color.Contains) ?? fallback;
        const string Frames = Doors + "Door_Frames/";

        if (wooden)
            return new Frame(
                $"{Frames}Door_Frame_Wood_{Color(WoodColors, "Dark")}_C_3x1.png",
                new SKRectI(168, 72, 201, 128), new SKRectI(399, 72, 431, 128), 0.95f, 0.05);

        var stone = Color(StoneColors, "Earthy");
        // A parede maciça é bem mais grossa: pede o batente maior.
        return tileset.WallKind?.Name == "Pedra maciça"
            ? new Frame(
                $"{Frames}Door_Frame_Stone_{stone}_B_3x1.png",
                new SKRectI(154, 60, 201, 140), new SKRectI(398, 60, 445, 140), 1.1f, 0.09)
            : new Frame(
                $"{Frames}Door_Frame_Stone_{stone}_A_3x1.png",
                new SKRectI(160, 60, 202, 140), new SKRectI(398, 60, 440, 140), 0.9f, 0.09);
    }
}

public sealed partial class DoorPiece
{
    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        // Uma porta pintada fundo na rocha aparece na tela de desenho (para apagar), nunca no mapa.
        if (Place == DoorPlace.Rock || layer != PieceLayer.Door) return;
        if (!DoorArt.TryPaint(context, this)) base.Paint(context, layer);
    }
}
